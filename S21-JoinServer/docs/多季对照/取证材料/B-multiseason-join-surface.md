# 老季 JoinServer 三源交叉取证 · 功能面清单

> 配套数据：`B-multiseason-join-surface.tsv`（85 条赛季×子项证据行，UTF-8 / Tab 分隔）

**取证口径（严格）**

- 判定"老季有"需 **≥2 个独立赛季的 `file:line` 运行时实现**；单源只作线索；`CREATE TABLE` 一律不算。
- 独立源集合 = `{S16, S9.5, S12}`。OpenMU 是 C# 参考实现、不是赛季，只作**概念对照**，不计入源数。
- TSV `独立源计数` 取值含义：
  - `3` = S16 + S9.5 + S12 都有运行时实现（**跨血缘，最强**）
  - `2` = 跨血缘两源（本清单实际未出现，已并入 `3` 或 `1`）
  - `2*` = S9.5 与 S12 都有，但两者同血缘（见 §0.2 的 diff 实测），**只能算 1 个实现、2 个赛季**
  - `1` = 仅 1 个赛季有实现
  - `0` = 仅 OpenMU（无链路，概念对照）
  - `-` = 基础设施/传输层，不参与计数
- 全文不用"可能/大概/推测"；无法确证的写 `未定`。

---

## §0 前置实测（决定判据强度）

### 0.1 S9.5 与 S12 是否真的"独立"

| 对比项 | 实测 | 结论 |
|---|---|---|
| `SProtocol.cpp`（JS 全部协议语义所在） | `diff` 输出 136 行差异，逐条核对全部为**空行/缩进/日志字符串格式**；`case 0x..` 分支、headcode 赋值、`DataSend` 调用点**零差异** | 同血缘 |
| `wsJoinServerCli.cpp`（GS→JS 传输层） | 351 行 vs 455 行，差异集中在 S12 新增的 `m_UseAuthProtocol`/`m_bUseRSA` 分支（S12:`wsJoinServerCli.cpp:287-353`）+ `SetRSA/SetPubKey`（S12:`wsJoinServerCli.h:29-31`）；S9.5 对应位置 `wsJoinServerCli.cpp:279-285` 是空壳 | 同血缘 + 1 处增量 |
| `ConnectServer/wsJoinServerCli.cpp` | 两季 **md5 完全相同**（`393167f290dd0c7f7530e0a56169fada`） | 同一文件复制 |

**后果（必须写进判据）**：S9.5 与 S12 满足"≥2 个赛季"的字面要求，但**不构成独立实现交叉验证**。凡是"只在 S9.5/S12 出现"的功能，实际只有 **1 份代码**在支撑，只能降级为**较强线索**，不能当"老季有"的硬判据。

### 0.2 一份"看着像源 3 其实是死代码"的陷阱

`E:/IGCN S21/IGCN-S9.5-完整版/zSources/ConnectServer/wsJoinServerCli.cpp` 与 `E:/IGCN S21/Sources S12/ConnectServer/ConnectServer/wsJoinServerCli.cpp` —— 两季 ConnectServer 目录里都有这个文件，但全目录 grep `wsJServerCli`（实例名）**命中 0 次**，`ConnectServer.cpp:12` 只 `#include` 而从不实例化。**ConnectServer 并不连 JoinServer，这两个文件是死代码，不能计为源。**

---

## 表 1 · S16 `LoginServer` 职责判定

**结论：是 JoinServer（账号/登录/换服中心），不是 ConnectServer（服务器列表/版本/端口分发）。**

而且是**重建版（TrinityCore 派生）**，其 GS↔JS 线格式与经典 MU 系**完全不同**，只能作功能面对照，不能作字节级协议对照。

| 判据 | 依据 `file:line` | 说明 |
|---|---|---|
| 入站 head 全是账号/换服语义 | `参考-S16-Legend/LoginServer/AuthSocket.cpp:21-40` | 12 个 handler：`CONNECT`/`PERCENT`/`ACCOUNT_RECONNECT`/`ACCOUNT_LOGIN`/`ACCOUNT_LOGOUT`/`ACCOUNT_SERVER_MOVE`/`ACCOUNT_SERVER_AUTH`/`ACCOUNT_KICK`/`COMPLETE_BAN`/`ACCOUNT_VALIDATE`/`ACCOUNT_TYPE`。**没有任何** 服务器列表 / 版本校验 / 端口下发 handler |
| `ServerList` 是"内部 GS 注册表"，不是"给玩家看的服务器列表" | `参考-S16-Legend/LoginServer/ServerList.cpp:61-93` | `ServerOpen/ServerClose/ServerSetInfo` 只维护 `server_map[server]` 的 online/percent/flag/type，供换服判定用；**没有** 面向客户端的序列化/发送函数 |
| `ServerList::CheckDestServer` 只服务换服 | `参考-S16-Legend/LoginServer/ServerList.cpp:128-198` | 入参是 `world/server/start_server`，出参是"可用目标 GS 编号"，纯换服选服逻辑 |
| `LoginQueue` 是登录请求队列 | `参考-S16-Legend/LoginServer/LoginQueue.h:103-141` | `Queue/Process/DisconnectAccount/KickAccount/ConnectAccount/GetAccountData`，全是在线账号生命周期 |
| 监听地址配置是 `LoginNetwork.*`，只接 GS | `参考-S16-Legend/LoginServer/Main.cpp:71-80` | `LoginNetwork.Port` / `LoginNetwork.BindIP`，ACK 只接受 GS 的 CONNECT |
| **反向证据**：玩家侧服务器列表在别的进程 | `参考-S16-Legend/Common/LoginServerPacket.h:16-34` | head 枚举里只有 `HEADCODE_LOGIN_SERVER_ACCOUNT_DUPLICATE`（GS 侧处理），没有任何 `SERVER_LIST` 类 head |
| **结构性证据**：线格式是自研 5 字节头 | `参考-S16-Legend/Common/PacketDefine.h:4-19` | `CUSTOM_PACKET_HEAD { uint8 headcode; uint16 size; uint16 server; }` + 从 0 递增的枚举；**不是** 经典 MU 的 `C1 len headcode`（`PBMSG_HEAD`）。故 S16 head 数值（0..12）与经典系（0x00..0xD3）**不可混用** |

---

## 表 2 · 三源功能面对照（33 个功能子项）

标记：`●` = 有运行时实现（可引 `file:line`）；`○` = 仅消费/仅语义对应；`—` = 无。

| # | 功能域 | 子项 | S16 | S9.5 | S12 | OpenMU | 出现在哪几个源 |
|---|---|---|---|---|---|---|---|
| 1 | 链路握手 | GS→JS 上线注册 | ● `AuthSocket.cpp:93` | ● `SProtocol.cpp:103` | ● `SProtocol.cpp:104` | — | S16 + S9.5 + S12 |
| 2 | 链路握手 | 上线注册应答·就绪 | ● `AuthSocket.cpp:101` | ● `SProtocol.cpp:122` | ● `SProtocol.cpp:125` | — | S16 + S9.5 + S12 |
| 3 | 链路握手 | 负载上报（人数/百分比） | ● `AuthSocket.cpp:105` | ● `SProtocol.cpp:947` | ● `SProtocol.cpp:976` | — | S16 + S9.5 + S12 |
| 4 | 账号登录 | 账号密码校验请求 | ● `AuthSocket.cpp:119` | ● `protocol.cpp:2539` | ● `protocol.cpp:2689` | ○ `LogInHandlerPlugIn.cs:36`（客户端直连 GS） | S16 + S9.5 + S12 |
| 5 | 账号登录 | 登录结果回执 | ● `LoginQueue.cpp:90` | ● `SProtocol.cpp:164` | ● `SProtocol.cpp:170` | ○ `LoginResult.cs:10` | S16 + S9.5 + S12 |
| 6 | 账号登录 | 三重失败封号 | ● `LoginQueue.cpp:206` | ● `SProtocol.cpp:223` | ● `SProtocol.cpp:229` | ○ `LoginResult.cs:56`（`ConnectionClosed3Fails=8`） | S16 + S9.5 + S12 |
| 7 | 账号登录 | 在线互斥（重复登录拦截） | ● `LoginQueue.cpp:183` | ● `SProtocol.cpp:176` | ● `SProtocol.cpp:182` | ● `LoginServer.cs:27` | S16 + S9.5 + S12（+OpenMU 概念） |
| 8 | 账号登录 | 异地/二次登录通知 | ● `Game/AuthServer.cpp:10` | ● `SProtocol.cpp:52` | ● `SProtocol.cpp:52` | — | S16 + S9.5 + S12 |
| 9 | 账号登录 | 账号下线通知 | ● `AuthSocket.cpp:136` | ● `SProtocol.cpp:137` | ● `SProtocol.cpp:141` | ● `LoginServer.cs:40` | S16 + S9.5 + S12（+OpenMU 概念） |
| 10 | 账号登录 | 登录失败回报（失败原因回抛） | — | ● `SProtocol.cpp:243` | ● `SProtocol.cpp:250` | — | 仅 S9.5 + S12（同血缘） |
| 11 | 账号登录 | 断线重连批量恢复 | ● `AuthSocket.cpp:112` | — | — | — | 仅 S16 |
| 12 | 换服/跨服 | 换服请求 | ● `AuthSocket.cpp:143` | ● `SProtocol.cpp:634` | ● `SProtocol.cpp:656` | — | S16 + S9.5 + S12 |
| 13 | 换服/跨服 | 换服应答（目标地址 + 4 段 auth） | ● `AuthSocket.cpp:200` | ● `SProtocol.cpp:693` | ● `SProtocol.cpp:718` | — | S16 + S9.5 + S12 |
| 14 | 换服/跨服 | 目标服鉴权请求（4 段 auth 回传） | ● `AuthSocket.cpp:222` | ● `SProtocol.cpp:796` | ● `SProtocol.cpp:825` | — | S16 + S9.5 + S12 |
| 15 | 换服/跨服 | 目标服鉴权应答（返回账号资料） | ● `AuthSocket.cpp:248` | ● `SProtocol.cpp:821` | ● `SProtocol.cpp:849` | — | S16 + S9.5 + S12 |
| 16 | 换服/跨服 | 目标服可用性·满载判定（实现侧） | ● `ServerList.cpp:95/128` | ○ 仅消费 `SProtocol.cpp:721` | ○ 仅消费 `SProtocol.cpp:721` | — | 仅 S16（实现） |
| 17 | 踢人/封禁 | 踢人·强制下线下发 | ● `AuthSocket.cpp:296` | ● `SProtocol.cpp:48`（0x07/0x09） | ● `SProtocol.cpp:48` | ○ `LoginAction.cs:116`（主动拒绝而非踢人） | S16 + S9.5 + S12 |
| 18 | 踢人/封禁 | 封禁下发（IP/MAC/序列号 或 BlockCode） | ● `AuthSocket.cpp:305` | ● `SProtocol.cpp:262` | ● `SProtocol.cpp:270` | ○ `LoginAction.cs:79`（读状态，无下发） | S16 + S9.5 + S12 |
| 19 | 安全校验 | HWID / 磁盘序列号校验 | ● `AuthSocket.cpp:314` | ● `protocol.h:285` | ● `protocol.h:285` | — | S16 + S9.5 + S12 |
| 20 | 运维推送 | 连接类型落库 | ● `AuthSocket.cpp:364` | — | — | — | 仅 S16 |
| 21 | 排队/负载 | 登录排队器 | ● `LoginQueue.h:103` | — | — | — | 仅 S16 |
| 22 | 在线状态 | 匹配库角色信息同步 | — | ● `SProtocol.cpp:975` | ● `SProtocol.cpp:1006` | — | 仅 S9.5 + S12（同血缘） |
| 23 | 计费/VIP | 点数·计费查询请求 | — | ● `protocol.cpp:2684` | ● `protocol.cpp:2842` | — | 仅 S9.5 + S12（同血缘） |
| 24 | 计费/VIP | 计费结果回执 | — | ● `SProtocol.cpp:282` | ● `SProtocol.cpp:291` | — | 仅 S9.5 + S12（同血缘） |
| 25 | 计费/VIP | VIP 购买记账 | — | ● `SProtocol.cpp:1000` | ● `SProtocol.cpp:1031` | — | 仅 S9.5 + S12（同血缘） |
| 26 | 运维推送 | 全服公告 | — | ● `SProtocol.cpp:84` | ● `SProtocol.cpp:84` | — | 仅 S9.5 + S12（同血缘） |
| 27 | 运维推送 | 指定用户公告 | — | ● `SProtocol.cpp:88` | ● `SProtocol.cpp:88` | — | 仅 S9.5 + S12（同血缘） |
| 28 | 运维推送 | 事件开始·事件控制 | — | ● `SProtocol.cpp:64` | ● `SProtocol.cpp:64` | — | 仅 S9.5 + S12（同血缘） |
| 29 | 运维推送 | 选项开关 | — | ● `SProtocol.cpp:72` | ● `SProtocol.cpp:72` | — | 仅 S9.5 + S12（同血缘） |
| 30 | 运维推送 | 好友邮件中继 | — | ● `SProtocol.cpp:76` | ● `SProtocol.cpp:76` | — | 仅 S9.5 + S12（同血缘） |
| 31 | 运维推送 | 爱心活动双向 | — | ● `SProtocol.cpp:495` | ● `SProtocol.cpp:515` | — | 仅 S9.5 + S12（同血缘） |
| 32 | 运维推送 | 退出码下发 | — | ● `SProtocol.cpp:60` | ● `SProtocol.cpp:60` | — | 仅 S9.5 + S12（同血缘） |
| 33 | 运维推送 | 挂机摆摊状态上报 | — | ● `SProtocol.cpp:988` | ● `SProtocol.cpp:1019` | — | 仅 S9.5 + S12（同血缘） |

**分档小计**：跨血缘三源齐 **16** 项；仅 S16 **4** 项；仅 S9.5+S12（同血缘）**13** 项。合计 33。

---

## 表 3 · ≥2 独立源确认的 JS 功能面（可直接当"老季有"判据）

### 3A · 跨血缘三项齐（S16 + S9.5 + S12）— **硬判据，16 项**

每一行都有 3 个独立赛季、3 套不同代码路径的 `file:line`。S16 与经典系连线格式都不同（`CUSTOM_PACKET_HEAD` vs `C1 len headcode`），却实现同一功能，这是最强证据。

| 功能 | S16 证据 | S9.5 证据 | S12 证据 |
|---|---|---|---|
| GS 上线注册 | `AuthSocket.cpp:93` | `SProtocol.cpp:103` | `SProtocol.cpp:104` |
| 上线注册应答·就绪 | `AuthSocket.cpp:101` | `SProtocol.cpp:122` | `SProtocol.cpp:125` |
| 负载上报 | `AuthSocket.cpp:105` | `SProtocol.cpp:947` | `SProtocol.cpp:976` |
| 账号密码校验请求 | `AuthSocket.cpp:119` | `protocol.cpp:2539` | `protocol.cpp:2689` |
| 登录结果回执 | `LoginQueue.cpp:90` | `SProtocol.cpp:164` | `SProtocol.cpp:170` |
| 三重失败封号 | `LoginQueue.cpp:206` | `SProtocol.cpp:223` | `SProtocol.cpp:229` |
| 在线互斥（重复登录拦截） | `LoginQueue.cpp:183` | `SProtocol.cpp:176` | `SProtocol.cpp:182` |
| 异地/二次登录通知 | `Game/AuthServer.cpp:10` | `SProtocol.cpp:52` | `SProtocol.cpp:52` |
| 账号下线通知 | `AuthSocket.cpp:136` | `SProtocol.cpp:137` | `SProtocol.cpp:141` |
| 换服请求 | `AuthSocket.cpp:143` | `SProtocol.cpp:634` | `SProtocol.cpp:656` |
| 换服应答（目标地址 + 4 段 auth） | `AuthSocket.cpp:200` | `SProtocol.cpp:693` | `SProtocol.cpp:718` |
| 目标服鉴权请求（4 段 auth 回传） | `AuthSocket.cpp:222` | `SProtocol.cpp:796` | `SProtocol.cpp:825` |
| 目标服鉴权应答（返回账号资料） | `AuthSocket.cpp:248` | `SProtocol.cpp:821` | `SProtocol.cpp:849` |
| 踢人·强制下线下发 | `AuthSocket.cpp:296` | `SProtocol.cpp:48` | `SProtocol.cpp:48` |
| 封禁下发 | `AuthSocket.cpp:305` | `SProtocol.cpp:262` | `SProtocol.cpp:270` |
| HWID / 磁盘序列号校验 | `AuthSocket.cpp:314` | `protocol.h:285` | `protocol.h:285` |

### 3B · 跨血缘双源 — **0 项**

本清单中凡 S16 有实现的功能，S9.5 与 S12 都是成对出现（同血缘），因此不存在"S16 + 经典系之一"这种形态。

### 3C · 仅 S9.5 + S12（同血缘两季）— **满足字面判据，但建议降级为"较强线索"，13 项**

两个赛季都有 `file:line`，但 `SProtocol.cpp` 协议部分零差异（§0.1），实质是**一份代码被两个赛季分布复制**。用于"老季有"时须标注"同血缘，未经跨谱系交叉验证"。

| 功能 | S9.5 证据 | S12 证据 |
|---|---|---|
| 登录失败回报（0x02 SDHP_JOINFAIL） | `SProtocol.cpp:243` | `SProtocol.cpp:250` |
| 匹配库角色信息同步（0x16） | `SProtocol.cpp:975` | `SProtocol.cpp:1006` |
| 点数/计费查询请求（0x06） | `protocol.cpp:2684` | `protocol.cpp:2842` |
| 计费结果回执（0x06） | `SProtocol.cpp:282` | `SProtocol.cpp:291` |
| VIP 购买记账（0xD3） | `SProtocol.cpp:1000` | `SProtocol.cpp:1031` |
| 全服公告（0x40） | `SProtocol.cpp:84` | `SProtocol.cpp:84` |
| 指定用户公告（0x41） | `SProtocol.cpp:88` | `SProtocol.cpp:88` |
| 事件开始/事件控制（0x60/0x61） | `SProtocol.cpp:64` | `SProtocol.cpp:64` |
| 选项开关（0x62） | `SProtocol.cpp:72` | `SProtocol.cpp:72` |
| 好友邮件中继（0x63） | `SProtocol.cpp:76` | `SProtocol.cpp:76` |
| 爱心活动双向（0x30/0x31） | `SProtocol.cpp:495` | `SProtocol.cpp:515` |
| 退出码下发（0x20） | `SProtocol.cpp:60` | `SProtocol.cpp:60` |
| 挂机摆摊状态上报（0x80） | `SProtocol.cpp:988` | `SProtocol.cpp:1019` |

---

## 表 4 · 仅单源出现（**不算"老季有"，只作线索**）

### 4A · 严格单赛季（只有 1 个赛季出现）— **4 项**

| 功能 | 唯一来源 | 为什么不能当判据 |
|---|---|---|
| 断线重连批量恢复 | S16 `AuthSocket.cpp:112` | S9.5/S12 的 GS 侧无任何"重连后补报在线账号"逻辑；经典系 JS 源码不在样本内，`未定` |
| 目标服可用性/满载判定（实现侧） | S16 `ServerList.cpp:95/128` | 经典系只能看到 GS **消费** `iResult`（`SProtocol.cpp:721`），判定实现方（经典 JS）**未在样本内**，故实现侧仍为单源 |
| 连接类型落库 | S16 `AuthSocket.cpp:364` | 经典系无对应 head，也无对应 SQL |
| 登录排队器 | S16 `LoginQueue.h:103` | 经典系 GS 侧无排队语义（直接 send），JS 侧源码 `未定` |

### 4B · 同血缘双季 = 实质单实现 — **13 项**

即表 3C 那 13 项。它们出现在 2 个赛季分布里，但**只有 1 份代码**。按"独立实现"口径应视同单源；按"≥2 个赛季"字面口径可算通过。**二者差 13 项，是本报告最需要评审确认的口径分歧点。**

### 4C · 仅 OpenMU — **0 项（无链路）**

OpenMU 全仓 `grep "JoinServer"` **命中 0 次**（`参考-OpenMU/src/LoginServer/LoginServer.cs:13` 只是个内存接口实现，不监听端口）。它的 `ConnectServer` 只处理 `0x05`（补丁/FTP）与 `0xF4`（服务器列表）（`ConnectServer/PacketHandler/ClientPacketHandler.cs:35-36`）。因此 OpenMU **不提供任何 GS↔JS 协议面证据**，只能作为"在线互斥 / 封禁 / 三重失败"这类**功能概念**的第 4 方语义参照。

---

## 表 5 · GS 客户端视角的 head 收发全集（S9.5 vs S12）

### 5A · GS → JS（发）— 14 个 head / 15 个调用点

| head | 结构 | 语义 | S9.5 证据 | S12 证据 | 两季一致 |
|---|---|---|---|---|---|
| `0x00` | `SDHP_SERVERINFO` | 上线注册 | `SProtocol.cpp:103`，发 `:117` | `SProtocol.cpp:104`，发 `:118` | ✅ |
| `0x01` | `SDHP_IDPASS` | 账号密码校验请求 | `protocol.cpp:2539`，发 `:2667` | `protocol.cpp:2689`，发 `:2825` | ✅ |
| `0x02` | `SDHP_JOINFAIL` | 登录失败回报 | `SProtocol.cpp:243`，发 `:258` | `SProtocol.cpp:250`，发 `:265` | ✅ |
| `0x04` | `SDHP_COMMAND_BLOCK` | 封号（BlockCode）回报 | `SProtocol.cpp:262`，发 `:278` | `SProtocol.cpp:270`，发 `:286` | ✅ |
| `0x05` | `SDHP_USERCLOSE_ID` | 下线通知（2 处） | `SProtocol.cpp:137`，发 `:146` / `:161` | `SProtocol.cpp:141`，发 `:150` / `:166` | ✅ |
| `0x06` | `SDHP_BILLSEARCH` | 计费点数查询 | `protocol.cpp:2684`，发 `:2692` | `protocol.cpp:2842`，发 `:2850` | ✅ |
| `0x16` | `SDHP_REQ_UPDATE_MATCHDB_USERCHARACTERS` | 匹配库角色信息同步 | `SProtocol.cpp:975`，发 `:985` | `SProtocol.cpp:1006`，发 `:1016` | ✅ |
| `0x30` | `SDHP_LOVEHEARTEVENT` | 爱心活动上报 | `SProtocol.cpp:495`，发 `:506` | `SProtocol.cpp:515`，发 `:521` | ✅ |
| `0x31` | `SDHP_LOVEHEARTCREATE` | 爱心活动创建 | `SProtocol.cpp:560`，发 `:568` | `SProtocol.cpp:584`，发 `:587` | ✅ |
| `0x7A` | `PMSG_REQ_MAPSVRMOVE` | 换服请求 | `SProtocol.cpp:634`，发 `:675` | `SProtocol.cpp:656`，发 `:697` | ✅ |
| `0x7B` | `PMSG_REQ_MAPSVRAUTH` | 目标服鉴权请求 | `SProtocol.cpp:796`，发 `:818` | `SProtocol.cpp:825`，发 `:846` | ✅ |
| `0x7C` | `PMSG_NOTIFY_MAXUSER` | 最大/当前在线人数上报 | `SProtocol.cpp:947`，发 `:956` | `SProtocol.cpp:976`，发 `:985` | ✅ |
| `0x80` | `PMSG_SET_OFFTRADE` | 挂机摆摊状态上报 | `SProtocol.cpp:988`，发 `:997` | `SProtocol.cpp:1019`，发 `:1028` | ✅ |
| `0xD3` | `ISHOP_VIP_BUY` | VIP 购买记账 | `SProtocol.cpp:1000`，发 `:1011` | `SProtocol.cpp:1031`，发 `:1042` | ✅ |

### 5B · JS → GS（收）— 16 个 head，`SProtocolCore` 单一 switch

| head | 结构 | 语义 | S9.5 证据（`SProtocol.cpp`） | S12 证据（`SProtocol.cpp`） | 两季一致 |
|---|---|---|---|---|---|
| `0x00` | `SDHP_RESULT` | 上线注册应答 | `:36` → `:122` | `:36` → `:125` | ✅ |
| `0x01` | `SDHP_IDPASSRESULT` | 登录结果 | `:40` → `:164` | `:40` → `:170` | ✅ |
| `0x06` | `SDHP_BILLSEARCH_RESULT` | 计费结果 | `:44` → `:282` | `:44` → `:291` | ✅ |
| `0x07` | `SDHP_BILLKILLUSER` | 计费踢人 | `:48` → `GJPUserKillRecv` | `:48` | ✅ |
| `0x08` | `SDHP_OTHERJOINMSG` | 异地登录通知 | `:52` → `JGOtherJoin` | `:52` | ✅ |
| `0x09` | `SDHP_BILLKILLUSER` | 强制下线 | `:56` → `GJPUserDisconnectRecv` | `:56` | ✅ |
| `0x20` | `SDHP_EXITMSG` | 退出码 | `:60` → `JGPExitCodeRecv` | `:60` | ✅ |
| `0x30` | `SDHP_LOVEHEARTEVENT_RESULT` | 爱心活动结果 | `:80` → `:511` | `:80` → `:515` | ✅ |
| `0x40` | `SDHP_NOTICE` | 全服公告 | `:84` → `:573` | `:84` | ✅ |
| `0x41` | `SDHP_USER_NOTICE` | 指定用户公告 | `:88` → `UserNoticeRecv` | `:88` | ✅ |
| `0x60` | `SDHP_EVENTSTART` | 事件开始 | `:64` → `JGPEventStart` | `:64` | ✅ |
| `0x61` | `SDHP_EVENTCONTROL` | 事件控制 | `:68` → `JGPEventControl` | `:68` | ✅ |
| `0x62` | `SDHP_OPTIONCONTROL` | 选项开关 | `:72` → `JGPOptionControl` | `:72` | ✅ |
| `0x63` | `PMSG_JG_MEMO_SEND` | 好友邮件中继 | `:76` → `JGPSendMail` | `:76` | ✅ |
| `0x7A` | `PMSG_ANS_MAPSVRMOVE` | 换服应答 | `:92` → `:693` | `:92` → `:718` | ✅ |
| `0x7B` | `PMSG_ANS_MAPSVRAUTH` | 鉴权应答 | `:96` → `:821` | `:96` → `:849` | ✅ |

**两季一致性总账**：发 14/14 一致，收 16/16 一致，**共 30 个 head 全部一致，零差异**。

### 5C · 从表 5 反推出的 3 条协议硬约束（实现老季 JS 时必须满足）

1. **`0x01 / 0x06 / 0x30 / 0x7A / 0x7B` 是双向复用同一 head**，用**不同 struct**区分方向（例：`0x01` 进 = `SDHP_IDPASS` 请求，`0x01` 出 = `SDHP_IDPASSRESULT`）。JS 侧不能靠 head 判断方向，只能靠连接角色。
2. **`0x07` 与 `0x09` 共用 `SDHP_BILLKILLUSER`**（S9.5 `SProtocol.h:130` / S12 `SProtocol.h:138` 注释 `HeadCode : 0x07, 0x09`），差异只在处理函数（踢人 vs 断连）。
3. **`0x7A` 换服 = 两段式**：源 GS 发 `0x7A` 拿"目标地址 + 4 段 `iJoinAuthCode`"，目标 GS 再发 `0x7B` 带 4 段码换账号资料。**4 段 auth 是跨服安全的核心**，S16 侧同样实现（`AuthSocket.cpp:150-153` 生成 / `:258-266` 校验），**跨血缘一致**，属最高置信度的老季行为。

### 5D · 样本内的注释错误（避免被误导）

`Sources S12/GameServer/GameServer/SProtocol.h` 的头部注释与实际 head **错位**，实现时**以 `SProtocolCore` 的 switch 为准**：

| 结构 | 注释写的 HeadCode | 实际 head（switch） |
|---|---|---|
| `SDHP_EVENTSTART` | `0x30`（`SProtocol.h:186`） | `0x60` |
| `SDHP_EVENTCONTROL` | `0x40`（`SProtocol.h:199`） | `0x61` |
| `SDHP_OPTIONCONTROL` | `0x41`（`SProtocol.h:213`） | `0x62` |
| `SDHP_LOVEHEARTEVENT_RESULT` | `0x61`（`SProtocol.h:247`） | `0x30` |
| `SDHP_NOTICE` | `0x62`（`SProtocol.h:283`） | `0x40` |
| `SDHP_USER_NOTICE` | `0x63`（`SProtocol.h:298`） | `0x41` |
| `PMSG_ANS_MAPSVRAUTH` | `0x7A ??`（`SProtocol.h:367`，原文带 `#error`） | `0x7B` |

---

## §6 结论（可直接引用）

1. **S16 `LoginServer` 是 JoinServer**，不是 ConnectServer。依据：入站 12 个 handler 全是账号/换服语义（`AuthSocket.cpp:21-40`）、`ServerList` 只是内部 GS 注册表（`ServerList.cpp:61-93`）、无任何面向玩家的服务器列表序列化函数。
2. **S16 与经典系线格式不兼容**（`CUSTOM_PACKET_HEAD` 5 字节 vs `C1 len headcode`），故 S16 只能作**功能面**第三源，不能作字节协议源。它能当第三源这一点反而使 §3A 的 16 项成为**跨谱系硬证据**。
3. **GS 侧 head 全集：发 14 个 / 收 16 个，S9.5 与 S12 逐个一致（30/30，零差异）。**
4. **不能当"老季有"判据的条目：严格单赛季 4 项**（断线重连、目标服可用性判定实现、连接类型落库、登录排队器）；**若按"独立实现"口径额外剔除同血缘的 13 项**，则共有 **17 项**不可作硬判据。
5. **可直接当判据（跨血缘 ≥2 源）：16 项**，全部集中在"链路握手 / 账号登录 / 换服 / 踢人封禁 / HWID 校验"这五块——这也正是老季 JoinServer 的真实职责边界。**运维推送（公告/事件/邮件/活动/VIP/计费）与匹配库同步这 13 项在样本中只有经典系一份实现，属老季"有"的较强线索而非硬证据。**
