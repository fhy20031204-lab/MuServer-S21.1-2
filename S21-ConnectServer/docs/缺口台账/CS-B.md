# CS-B 功能面对照：传输 / accept / 槽位 / 分帧 / 白名单 / 限速 / greeting / keepalive

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。
> ★ **2026-11-06 现值横幅**：本页判定为 2026-10-24 快照，条目现值一律以 [前轮审计归档 §一](前轮审计归档_28至34号_2026-11-04.md) + [总账 §一/§二](../ConnectServer_现状与功能对照.md) 为准；本页已知过期行（勿按本页下结论）：B-22（改判有差·P3：Type2/450 支结构不可达）、~~B-23（有差·P3）~~ **B-23 已闭合（2026-11-06 施工轮：首读失败按原生 `0x140010DD0:110-117` 分流 `(CSocketManager::ServerAcceptThread,715)` 落码 + 台架第 4 类断言，现值=一致；总账 §〇 施工轮、归档 §一 AUDIT-01 行）**。

- **lane**：B（ConnectServer 客户端面，仅 S21-ConnectServer 一个服务）
- **主侧文件**：`S21-ConnectServer/src/ClientSession.cs`、`S21-ConnectServer/src/ConnectServerHost.cs`、`Common/Protocol/src/MuPacketStreamDecoder.cs`、`MuPacketFrame.cs`、`MuPacketHeader.cs`、`S21-ConnectServer/src/ConnectServerOptions.cs`（门限值来源）
- **原版锚点**：`sub_140010280`（DataRecv）、`sub_140010DD0`（accept 线程 StartAddress）、`sub_140010C20`（fnCondition）、`sub_140002CF0`（槽初始化+greeting）、`sub_140002BB0`（槽构造）、`sub_140016E80`（10000×112 槽池）、`sub_140010740`（DataSend）、`sub_140010900`（断开重置+审计）、`sub_140001920`（enabledType 写入）、`sub_1400047C0`（worker 分发/DefPack）、socket 工具族 `sub_140002F70/2FB0/3160/32F0/34B0`
- **判定口径**：只判职责与结构；码值/寄存器/偏移/包长/变量名不计；原版缺陷单独标注、不计我方缺陷。

## 一、结论

30 项判定：**一致 18 / 有差 7 / 缺失 1 / 加严 1 / 未复刻 3 / 证据不足 0**；其中原版缺陷登记 2 项（B-17/B-18，won't-fix）。**P0 = 0**。

客户端面主干（greeting → accept 三门 → 入口 <3 → C1/C2 头门 → [1]/[2] 尺寸门 → 白名单 → 限速 → 分发）门序与原生 `sub_140010280` 逐行对齐；`>=` 限速边界、`[2]` 双空格、DefPack 双空格、`invalid packet` 无空格格式均逐字复刻。窗口起点争议裁定为**连接时刻起算**（原生 `sub_140002CF0` 写 +104=GetTickCount；主侧构造函数起算）——非首包重置。

**P1（2 条，我方缺陷，可修）**：B-11 非 C1/C2 头+坏尺寸的门序倒置；B-27 `_ipCounts` 槽位耗尽路径泄漏。
**P2（8 条）**：B-03/B-04 为有意偏离（加严/钳制，已注释）；B-06/B-19/B-20/B-21/B-22/B-29 为结构/边缘差异，其中 B-22（DataSend 2048 门缺失）修复成本最低。

## 二、覆盖表

| ID | 功能点 | 判定 | 严重度 | 原版锚点 → 主侧 |
|----|--------|------|--------|------------------|
| B-01 | greeting C1 04 00 01（accept 后即发） | 一致 | — | 0x140002CF0 → ClientSession.cs:85 |
| B-02 | accept 三门顺序 AntiDDos→MaxIpConnection→slot | 一致 | — | 0x140010DD0/0x140010C20 → ConnectServerHost.cs:250-273 |
| B-03 | UseControlIP=off 原生连带短路 AntiDDos | 加严 | P2 | 0x140010C20:19 → ConnectServerHost.cs:250-257 |
| B-04 | MaxIpConnection 边界与 0 语义（原生 0=全拒，主侧钳 1） | 有差 | P2 | 0x140010C20:67-71 → ConnectServerHost.cs:301-311 |
| B-05 | 槽位池 10000×112B | 一致 | — | 0x140016E80 → ConnectServerHost.cs:27 |
| B-06 | 槽位选择（最旧>10s 优先+游标环形+满扫丢弃） | 有差 | P2 | 0x140010DD0:46-94 → ConnectServerHost.cs:293-299,437-445 |
| B-07 | 入口缓冲<3 → type4+close（301） | 一致 | — | 0x140010280:40-50 → ClientSession.cs:100-105 |
| B-08 | 头非 C1/C2 → type4+close（333，无日志） | 一致 | — | 0x140010280:65-74 → ClientSession.cs:195-206,131-139 |
| B-09 | 帧长<3 → [1] 日志+close（不写 type） | 一致 | — | 0x140010280:80-95 → ClientSession.cs:159-176 |
| B-10 | 帧长>0x800 → [2] 日志+close（双空格） | 一致 | — | 0x140010280:96-111 → ClientSession.cs:169-173 |
| B-11 | 非 C1/C2 头+坏尺寸：门序倒置 | **有差** | **P1** | 0x140010280:57-111 → MuPacketStreamDecoder.cs:111-119 |
| B-12 | 白名单集合（0x01FF/0x05/0xF4 03\|06/0xFE 00） | 一致 | — | 0x140010280:112-129 → ClientSession.cs:213-220 |
| B-13 | 白名单拒绝 → invalid packet+type3（353） | 一致 | — | 0x140010280:130-141 → ClientSession.cs:221-232 |
| B-14 | 限速 1s 窗 + `>=` 边界（368，无日志） | 一致 | — | 0x140010280:146-161 → ClientSession.cs:413-439 |
| B-15 | 限速位置（白名单后、仅完整帧） | 一致 | — | 0x140010280:143-151 → ClientSession.cs:234 |
| B-16 | 0xFE keepalive：DefPack 日志+永不回帧 | 一致 | — | 0x1400047C0:172-182 → ClientSession.cs:278-283 |
| B-17 | C2 声明 3：原生读未初始化内存 | 未复刻 | 原版缺陷 | 0x140010280:65-79 → MuPacketStreamDecoder.cs:88-97 |
| B-18 | C1 声明 3 / 1-2B 尾巴：同类越界读 | 未复刻 | 原版缺陷 | 0x140010280:52-79,205-216 → MuPacketStreamDecoder.cs:55-124 |
| B-19 | DataRecv 出口：2056B 队列+worker vs 内联 | 有差 | P2 | 0x140010280:162-226 → ClientSession.cs:107-116 |
| B-20 | decoder 缓冲阀 2×MaximumPacketSize（主侧独有） | 有差 | P2 | — → MuPacketStreamDecoder.cs:49-52 |
| B-21 | recv 缓冲容量（2048B/槽 vs 0x2400+常驻） | 有差 | P2 | 0x140002CF0 → ClientSession.cs:21 |
| B-22 | DataSend 2048 门+Type1/2 日志+480/450 审计 | 缺失 | P2 | 0x140010740 → ClientSession.cs:536-547 |
| B-23 | WSARecv 失败路径（日志+715 审计） | 一致 | — | 0x140010DD0:107-117 → ClientSession.cs:122-130 |
| B-24 | 断开重置槽位（+88/+104/HWID/DisconnectLog） | 一致 | — | 0x140010900 → ConnectServerHost.cs:458-466,609-626 |
| B-25 | 槽位耗尽静默丢弃（无 kick） | 一致 | — | 0x140010DD0:90-94 → ConnectServerHost.cs:264-273 |
| B-26 | AntiDDos 与并发两套独立计数 | 一致 | — | 0x140001920/0x140002CF0 → ConnectServerHost.cs:36,606-607 |
| B-27 | `_ipCounts` 耗尽路径不回滚（泄漏） | **有差** | **P1** | 0x140010DD0:90-94 → ConnectServerHost.cs:257-273 |
| B-28 | 0x38 DEVS 帧客户端面处置 | 一致 | — | 0x140010280:65-74 → MuPacketStreamDecoder.cs:98-106 |
| B-29 | 内部 [Connection] socket 工具族 | 未复刻 | P2 | 0x140002F70/2FB0/3160/32F0/34B0 → 无 |
| B-30 | 每 IP 并发计数时机（+1 槽初始化/-1 断开） | 一致 | — | 0x140002CF0/0x140010900 → ConnectServerHost.cs:301-311,618-625 |

## 三、P0 / P1 / P2 缺口逐条

**P0：无。** 客户端面协议主干无断链。

### P1（2 条，我方缺陷）

1. **B-11 非 C1/C2 头 + 坏尺寸的门序倒置**（`0x140010280:57-111` vs `MuPacketStreamDecoder.cs:111-119` + `ClientSession.cs:195-206`）
   原生先判 C1/C2（否则 333 type4、无日志）再判尺寸；主侧尺寸判定在 decoder 内先行。对「C3/C4/0x38 且声明 <3 或 >0x800」：原生 = 333 hard ban 无日志；主侧 = 打 `[1]/[2]` size-error 日志 + 关闭且不写 violation。**双重偏离**：多打一条原生不可能出现的日志 + 少记一次 type4。
   修复：把 C1/C2 头判定前置到尺寸判定之前（或 decoder 对非 C1/C2 头改抛 Unsupported-header 异常走 333 路径）。

2. **B-27 `_ipCounts` 在槽位耗尽路径泄漏**（`ConnectServerHost.cs:257-273` vs 原生 `0x140010DD0:90-94`）
   TryAdmitIp 先 +1，TryReserveSlot 失败只 Dispose 不回滚；原生 +1 只发生在槽初始化，拒绝/丢弃都不碰 ::Block。槽池占满（10000 并发）期间，每个被丢连接使该 IP 计数永久虚高，累计到 MaxIpConnection 后**持久误拒**（重启才恢复）——拥塞/攻击后对受害 IP 的级联风险真实存在。
   修复：耗尽分支回滚计数，或调整为先预约槽位后计数。

### P2（8 条）

3. **B-22 DataSend 2048 门 + Type1/Type2 日志 + 480/450 审计缺失**（`0x140010740` vs `ClientSession.cs:536-547`）——唯一 `缺失` 项。原生超 2048 拒发并审计；主侧无尺寸门。常规帧均 <2048（ServerList 需 >510 台才越界）。修复成本最低，建议补。
4. **B-19 DataRecv 出口架构**（`0x140010280:162-226`）——原生 2056B 记录环形队列 + semaphore + worker 池；主侧内联 await 分发。门序语义一致；主侧按连接严格串行（更确定），原生多 worker 可能并行处理同连接相邻帧。
5. **B-06 槽位选择策略**（`0x140010DD0:46-94`）——无 10s 宽限/最旧优先，FIFO 复用替代环形游标；只影响 Index 编号与 churn 期周转。另补记：pass1 还要求 +72/+80 两缓冲已分配（前期文档复述遗漏）。
6. **B-20 decoder 缓冲阀**（`MuPacketStreamDecoder.cs:49-52`）——主侧独有安全阀（2×MaximumPacketSize）。已按纪律隔离：专 catch、非 [SocketManager] tag、不写 enabledType、LastRejectedSize=-1 不泄漏进 [1]/[2] 行（异常先于 TryRead 抛出，且 size-error 拒绝即关会话无陈旧值）。
7. **B-21 recv 缓冲容量**（2048B/槽 vs 0x2400+常驻累积）——0x800 门限一致，容量差不改变分帧判定。
8. **B-04 MaxIpConnection=0 语义**（有意钳制 0→1；原生 0=全拒陷阱）——`ConnectServerOptions.cs:22-27` 已注释。
9. **B-03 UseControlIP=off 短路范围**（有意加严：ban 表保持武装）——`ConnectServerHost.cs:243-249` 已注释。
10. **B-29 内部 [Connection] socket 工具族未复刻**（设计选择：CS 不拨 JS/GS；UDP 心跳 ingress 已覆盖状态面；F4 门中 TCP 链路条件恒真已声明）。业务面对照归 server-list/heartbeat lane。

### 原版缺陷登记（won't-fix，不计我方缺陷、不断言）

- **B-17** C2 声明 3：原生过 `<3` 检查后读 v9[3]/v9[4] 越界（未初始化内存）作 head/sub。主侧以 `headerSize=4` 确定性判 `[1]` 关闭，属安全替代。
- **B-18** C1 声明 3 / 1-2 字节尾巴：同类越界读。主侧严格等齐字节；「C1 声明 3」产出 sub=0 空 body 帧 vs 原生未初始化 sub，最终多同落 353。

## 四、对前期取证的订正清单（3 条）

1. **CS-AntiDDos取证.md:160 订正**：旧述「`[1]/[2] Protocol size error` … → 封 Type 4」不准确。伪码 `0x140010280:80-111` 两支均只调 `sub_1400118A0` 日志后 `goto LABEL_49` 关闭，**不写 enabledType**（与主侧 `ClientSession.cs:161-175` 注释一致）。仅入口 <3（0x12D）与非 C1/C2 头（0x14D）写 type4。
2. **CS-本轮实装.md:67 订正（过期）**：「包速率窗口…本实现用 DateTime 重置近似；边界抖动 ≤1 帧」已过期——现实现为 `Environment.TickCount64` + 构造时起算，重置条件 `>1000ms`、`++count >= max` 与原生逐字一致，**无边界抖动**。顺带裁定窗口起点争议：**连接时刻起算**（原生 `sub_140002CF0` 在 accept 时写 +104=GetTickCount；断开时 `sub_140010900` 复位），非首包重置。
3. **CS-槽位与热重载取证.md 补记**：两段扫掠的主体复述与伪码一致，需补——pass1 除「空闲 >10s（>0x2710 严格大于）且最旧」外，还要求该槽 +72/+80 两个 WSA 缓冲都已分配（`0x140010DD0:53-55`）；纯未初始化槽只走 pass2 游标环形。

## 五、方法与边界

- 全部判定基于伪码直查（`cs_fn.py` 抽取 `0x140010280/0x140010DD0/0x140010C20/0x140002CF0/0x140002BB0/0x140016E80/0x140010740/0x140010900/0x140001920/0x1400047C0` 及 socket 族）+ 主侧源码行号核对；取证文档仅作起点，过期表述已按第四条订正。
- 未逐条展开的邻居面（HWID 0x01 业务解码、0x05 版本比对细节、F4 03/06 业务门、ServerList 热重载、AntiDDos 阶梯内部）归对应 lane，本报告只在门序/传输面涉及。
- 无 `证据不足` 项；B-11/B-27 两条 P1 均有伪码+主侧双向行号证据，修复建议见上。
