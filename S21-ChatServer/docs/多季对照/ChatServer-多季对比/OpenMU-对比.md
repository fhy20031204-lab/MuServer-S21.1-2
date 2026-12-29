# ChatServer 多季对比：S21 重写版 vs OpenMU ChatServer(+ExDbConnector / Dapr.Host)

> 日期：2026-11-03。执行者：MU 服务端多季对比子 agent（ZCode）。
> 主侧 = 本仓 S21 .NET 8 重写（`S21-ChatServer/src`，23 文件）；对手侧 = `E:\IGCN S21\参考-OpenMU`（MIT 开源，S6 时代协议参照系）的 `src/ChatServer`（本体）、`src/ChatServer/ExDbConnector`（独立宿主工程，注意它在 ChatServer 目录之下而非 src 直下）、`src/Dapr/ChatServer.Host`（Dapr 宿主壳）。
> 一句话结论：**两侧是"同一聊天室业务、两代协议底座"的关系——客户端 0x00/0x01/0x04/0x05 码族、C1 3A 注册帧、0xA0/0xA1 桥、C1 2C A0 票据帧全族同构（判定一致/等价替代）；OpenMU 特有面（Dapr 宿主/HTTP API/进程内 FriendServer 分工/抓包面板/OpenTelemetry）与主侧特有面（0x50 IP 准入、A2 重邀+待投、限流、status/stop 运维、PACKET_LOG/MESSAGE_LOG、崩溃转储、原版 A/B 探针）互为空集；「差异(新)」0 条。任务卡"EXDS 主动连 ChatServer"方向锚点已被本仓 EXDS 取证撤销——两侧都是 ChatServer 主动外拨，方向判一致。**

判定词口径（沿袭 `_三季逐函数对比/01-对比规范.md`、`S21-ConnectServer/docs/多季对照/00-总览与方法.md`(2026-11-04 迁入)）：`一致` / `等价替代` / `差异(已登记-<ID>)` / `差异(新)` / `对方独有` / `主侧独有` / `主侧无此面`。只看整体功能与结构；码值（head/sub/码号/注册 id/端口/容量常量）、字节序、跨代帧长一律不算差异。OpenMU 差异化功能定性为**参照系差异**（可选增强，不进缺口分母）；主侧差异查底册 `四小服功能查找_CS_JS_Chat_ExDB_2026-10-26.md` §三 3.2 与 `S21-ChatServer/docs/ChatServer_现状总账_2026-09-17.md` §5.3。注释只是线索，本册全部判定已回两侧源码核对，证据给相对各自根目录的 file:line。

## 一、语料与规模

| 侧 | 根 | 文件 | 行数 | 成员/测试规模 |
|---|---|---|---|---|
| 主侧（S21 重写，net8.0-win-x64，ChatServer.Rewrite） | `S21-ChatServer/src` | 20 个 .cs + csproj + ChatServer.ini + .template = **23 文件** | .cs 共 **10,760**（生产 16 cs **5,584**；台架 4 cs **5,176**） | 432 个 Roslyn 语法成员（`S21-ChatServer/docs/函数对照/00-当前源码索引.md`）；台账本册 §四 |
| OpenMU ChatServer 本体 | `src/ChatServer` | 11 .cs（含 2 个 AssemblyInfo） | **1,366**（实读 10 类 1,355） | 既有注释册 `_函数对照表/ChatServer/01-ChatServer.md` 记 **101 成员/16 源文件**（含 ExDbConnector），100% 已注释 |
| OpenMU ExDbConnector（独立宿主） | `src/ChatServer/ExDbConnector` | 5 .cs | **537** | ExDbClient 8 成员、Program/Settings/Plugin 各 1~3 |
| OpenMU Dapr 宿主壳 | `src/Dapr/ChatServer.Host` | 4 .cs | **225** | HostedServiceWrapper/Controller/DefinitionExtensions/Program |
| OpenMU 合计 | — | **20 .cs** | **2,128** | — |
| OpenMU 测试 | `tests/MUnique.OpenMU.ChatServer.Tests` | 5 .cs | **665** | 3 个测试类 **26 个测试方法**（ChatClient 10 / ChatRoom 13 / ChatRoomManager 3） |
| OpenMU 支撑设施（对照时按底座同地位读） | `src/Network`（Listener 167 行 / Connection 354 行）、`src/Network/Packets/ChatServer`（ChatServerPackets.xml 生成件）、`src/Interfaces`（IChatServer / IFriendServer / ChatServerAuthenticationInfo）、`src/FriendServer/FriendServer.cs`（IChatServer 消费方） | — | — | 聊天封包 7 个定义全部 XML 声明（ChatServerPackets.xml） |

主侧台架口径：SelfTest 317 / GapRegressionSelfTest 2,145 / IntegrationSelfTest 1,540 / OriginalCompatibilityProbe 1,174 行，均为 `--self-test` / `--integration-test` / `--probe-original` 入口台架，不参与生产协议路径（`Program.cs:15-27`）。

## 二、结构对比

### 2.1 工程/宿主/模块映射

| OpenMU 侧 | 主侧 | 对应关系 |
|---|---|---|
| `ChatServer/ChatServer.cs`（IChatServer 实现，376 行，状态机 Started/Starting/…+PropertyChanged） | `ChatServerHost.cs`（IAsyncDisposable，RunAsync 总入口） | 宿主核心：监听、受理、清理泵、关停 |
| `ChatServer/ChatServerListener.cs` + `Network/Listener.cs:17` | `ChatServerHost.cs:124-283`（TcpListener backlog 5 + accept 循环） | TCP 受理；OpenMU 按 ClientVersion 挑解密器插件（ChatServerListener.cs:66-71），主侧原生白名单+限流 |
| `ChatServer/ChatClient.cs`（IChatClient 实现） | `ClientSession.cs` + `ChatServerHost.cs` 派发段 | 会话：收包分派、认证、发帧、登出 |
| `ChatServer/ChatRoom.cs` + `ChatRoomManager.cs` | `ChatRoomRegistry.cs`（单类含房表+票据表） | 房间/票据状态；OpenMU 房号池 0..65534、主侧房/票各 5000 上限 |
| `ChatServer/ChatServerEndpoint.cs` + `ChatServerSettings.cs` + `ExDbConnector/Settings.cs`(ChatServer.cfg) + Dapr `ChatServerDefinition`（DB） | `ChatServerOptions.cs` + `IniDocument.cs` + `ChatServer.ini[.template]` | 配置体系：DB 实体/简易 kv/ini 三种来源 vs 原生 GetPrivateProfile 语义复刻 |
| `ChatServer/ExDbConnector/ExDbClient.cs`（独立宿主工程，桥） | `UpstreamConnection.cs` + `ChatServerHost.cs:864-1048` | 上游桥：注册、A0/A1 消费、C1 2C A0 票据回帧 |
| `Dapr/ChatServer.Host`（4 文件：HTTP Controller / HostedService / Definition 转换 / Program） | ——（无对应宿主壳） | OpenMU 把 ChatServer 包成 Dapr 服务：配置来自 Persistence、`ChatServerController.cs:28-53` 暴露 RegisterClientAsync/CreateChatRoomAsync HTTP API、MetricsRegistry+OpenTelemetry（Host/Program.cs:24-27） |
| `Interfaces/IChatServer.cs` + `ChatServerAuthenticationInfo.cs`（进程内/跨服接口与票据 DTO） | ——（跨服全走 EXDS/JS 桥帧） | OpenMU 好友服进程内直调：`FriendServer.cs:166-201` 调 `_chatServer.CreateChatRoomAsync/RegisterClientAsync`；主侧同业务动作=EXDS 0xA0/0xA1 |
| `Network/Packets/ChatServer/ChatServerPackets.xml`（7 封包 XML 声明→生成 Ref 结构） | `ChatProtocol.cs` 手组帧 | 出/入站帧：同一线字节族，声明式生成 vs 逐字节手组 |
| `tests/MUnique.OpenMU.ChatServer.Tests`（xUnit，665 行） | `SelfTest/IntegrationSelfTest/GapRegressionSelfTest/OriginalCompatibilityProbe` | 测试面：管线字节断言 vs 自检/集成/缺口回归/原版 A/B 活体探针 |

### 2.2 线程与 IO 模型

| | OpenMU | 主侧 |
|---|---|---|
| 受理 | `Listener.Start()` accept 循环 → ClientAccepting/ClientAccepted 事件（ChatServerListener.cs:50-58） | `AcceptTcpClientAsync` 循环，单失败不断服（ChatServerHost.cs:183-227） |
| 会话 IO | `Connection`（Pipelines.Sockets.Unofficial + PacketPipeReaderBase，Connection.cs:25）事件回调 `PacketReceived`；`ChatClient` 构造里 fire-and-forget `BeginReceiveAsync`（ChatClient.cs:58）；收包拷进固定 0xFF 缓冲（ChatClient.cs:39,207） | 每会话 async 读循环 + `ChatPacketStreamDecoder` 跨 recv 累积（客户端 9216B headroom 封顶、上游 0x80000，ChatServerHost.cs:566-691）；DESX C3/C4 解封后 Xor32 还原（ChatServerHost.cs:623-649） |
| 发送 | 直写 `connection.Output`，无队列无上限（ChatClient.cs:95-107） | 每会话单写泵 Channel + 0x40000 挂起门 + Type 1/2/4 溢出语义（ClientSession.cs:13,95-135，原生 sub_140015240 口径） |
| 定时器 | 2 个 System.Timers.Timer：客户端 60s 空闲清理 / 房间 5s 闲置清理（ChatServer.cs:248-256） | 3+ PeriodicTimer：10s 票据/空房清扫、1s 闲置回收+待投+status 节流、250ms stop.request 监视（ChatServerHost.cs:748-862; Program.cs:168-181），双泵 degraded 标记自愈 |
| 上游重连 | `while (!socket.Connected)` 循环，失败 10s 重试（ExDbClient.cs:63-87） | 双链各 10s 定距重连、0x80000 有界待发单写泵、半写续传（UpstreamConnection.cs:47-157,372-530） |
| 关停 | ShutdownAsync：停定时器→停监听→快照逐客户端 LogOff（ChatServer.cs:199-232） | lifetime 取消→监听停→会话快照处置→有界等待→status 写 stopped（ChatServerHost.cs:229-283; Program.cs finally） |

### 2.3 跨服分工（好友/信件 vs 聊天室）

- OpenMU 全栈**无独立 ExDB 进程**：好友+信件在 FriendServer（`IFriendServer.cs:34-108`：ForwardLetter/FriendResponse/PlayerEnteredGame/…/CreateChatRoomAsync/InviteFriendToChatRoomAsync），聊天室创建由 GameLogic `ChatRequestAction.cs:22-33` → `IFriendServer.CreateChatRoomAsync` → FriendServer 进程内调 `IChatServer`（FriendServer.cs:160-186，注释自认 TODO 该直依赖）→ `IFriendNotifier.ChatRoomCreatedAsync` 回 GameServer（GameServer.cs:388）把票据经游戏连接下发客户端。`ExDbConnector` 是**可选外桥**，仅为对接 MuEmu/IGCN 式外部 ExDB。
- 主侧：聊天室创建/邀请票据经 **EXDS 桥帧**（0xA0 开房回双票据、0xA1 邀请回单票据、0xA2 重邀推票、0x50 IP 授权），票据到达客户端的最后一跳=EXDS→GS→客户端；主侧 ChatServer 不认识好友/信件业务。

**判定：等价替代（同一业务链的两代承载）**——"GS 好友聊天→开房→双票据→客户端凭票进房"结构同构，承载面（进程内接口+通知器 vs ExDB 桥帧）属参照系差异。

## 三、功能面对照

### 面 1：入口与宿主形态

- OpenMU：三种形态——①ExDbConnector 控制台（Serilog+ChatServer.cfg，`ExDbConnector/Program.cs:30-78`）；②Dapr 泛型主机（等数据库初始化→ConvertToSettings→StartAsync，`ChatServerHostedServiceWrapper.cs:39-53`）；③类库本体可被 Startup 单进程装配（`src/Startup/Program.cs:302`）。
- 主侧：单一 .NET 8 控制台（`Program.cs:8-31`），CLI 开关 --self-test/--integration-test/--probe-original/--run-for-ms/--port/--config、stop.request 优雅停机、status.fatal 兜底。

**判定：等价替代**（宿主/进程装配）。Dapr/HTTP/DB 配置/度量 = **对方独有**；stop.request/status/CLI/崩溃兜底 = **主侧独有**（运维扩展，总账 §2.1）。

### 面 2：监听、分帧与加密层

- OpenMU：单端口（ChatServer.cfg `ChatServerListenerPort=55980`，ExDbConnector/Program.cs:50）；分帧在 Network.Connection；解密按端点 ClientVersion 从插件取 **Xor32**（仅 C2S 方向，CreateEncryptor 返回 null，ConfigurableNetworkEncryptionPlugIn.cs:40-54），聊天正文与 token 再过 **Xor3**（ChatClient.cs:23-35）。无 DESX/C3/C4 面。
- 主侧：单口 `ChatServerPortTCP`（55980；`ChatServerPort`=55906 只是注册广播用的内部口，不监听，ChatServerHost.cs:128-135）；分帧 `ChatPacketStreamDecoder`（C1/C2/C3/C4、size<3 原生等待、[1]/[2] 拒绝行、2 倍积压门）；**DESX** C3/C4 解封（ChatDesx.cs:151-227，原生 sub_140014870+sub_14000F5E0 复刻）+ Xor32 还原 + Xor3 正文；9216B 帧顶/2048B 派发顶、MaxPacketPerSecond 限流。

**判定：等价替代**（受理+分帧+Xor3 同钥 {FC,CF,AB}+Xor32 同 32B 钥 `AB 11 CD FE … 4E 4D`，主侧 ChatProtocol.cs:11-17 与 OpenMU ChatServer.cfg:17 逐字节同表；初版引 cfg:14 系注释副本行，生效键在 17 行）。DESX/C3C4 层、限流、尺寸门细部 = **主侧独有**（S21 原生）；按版本插拔解密器 = **对方独有**（参照系）。

### 面 3：客户端认证（0x00，房号+票据）

- OpenMU：`ChatClient.AuthenticateAsync`（ChatClient.cs:258-287）——roomId=MakeWord([4],[5])，token=Xor3 解 [6..16) 10 字节后 `uint.TryParse`，房查无/token 非整/TryJoin 失败三条路径全部 LogOff 断开。
- 主侧：`ChatProtocol.TryReadAuthentication`（ChatProtocol.cs:218-242，同偏移同长度同 Xor3 同 atoi 语义）+ `AuthenticateClientAsync`（ChatServerHost.cs:1108-1197）——认证帧原生顺序"打印原文→atoi→AuthGet"，C2/C4 形同收（原生绝对偏移），已认证会话拒绝二次认证（加固，原生会孤儿旧房间）。

**判定：一致**（解析语义逐字段同构）。失败处置：OpenMU 三路全断开 vs 主侧保连可重试（原生）——**对方独有**（严处置属参照系，不判差）。

### 面 4：房间聊天（0x04）与成员面（0x01 Joined/Left、C2 02 列表）

- 聊天下行：主侧 `ForwardChatMessage` 原样转发客户端密文字节、只覆写 [3]=发送者槽（原生怪癖保留，ChatProtocol.cs:304-331）；OpenMU 解密成字符串再 UTF8 重编码回发（ChatClient.cs:88-108），messageLength 强转 byte 无校验（其注释册自记截断风险）。
- 成员加入：两侧同为 `C1 01 sub0 + Index@4 + Name@5×10`（主侧 BuildMemberUpdate ChatProtocol.cs:350-360 ↔ OpenMU ChatRoomClientJoined，ChatServerPackets.xml "ChatRoomClientJoined"）。
- 成员列表：两侧同为 `C2 02 + count@6 + 11B 块(Index+10B Name)@8`（主侧 BuildMemberList ChatProtocol.cs:362-381 ↔ OpenMU ChatRoomClientsRef，XML ClientCount@6/Clients@8/结构 11B）；主侧 @4 另写会话索引（原生字段），OpenMU 留零；主侧按 10 人截断。
- 成员离开：主侧 `C1 01 sub1` 同帧（BuildMemberUpdate joined=false）；OpenMU ChatRoomClientLeft 同布局。

**判定：一致**（三帧布局逐字段同族）；转发方式（原帧透传 vs 解码重编码）与编码面（Latin1 字节保持 vs UTF8）= **等价替代**内参照系差异。

### 面 5：保活（0x05）与空闲回收

- OpenMU：0x05 只记 Debug，任何合法 C1 都刷 `LastActivity`（ChatClient.cs:214），60s 无活动即 LogOff（ChatServer.cs:325-349，ClientTimeout=1min/清理周期 60s，ChatServerSettings.cs:40-46）。
- 主侧：0x05 仅认证会话（RequestedRoom 非空）刷 `LastKeepAliveUtc`（原生 sub_1400171C0 门，ChatServerHost.cs:1068-1088），1s 泵对 30s 无 0x05 的认证会话回收（原生 0x1400067C0，ChatServerHost.cs:824-845）；tick 初值差（原生 0 → 主侧满 30s 宽限）为总账已接受差异。

**判定：等价替代**（保活→空闲回收结构同构；窗口常量与刷新触发面差异=参照系/常量，不判差）。

### 面 6：离房与断线（0x01/0x02 静默、退房广播）

- 两侧都把客户端 0x01/0x02 吞掉不动作（主侧原生 sub_14000B300 口径，ChatServerHost.cs:1060-1064；OpenMU case1/2/3 "从未抓到、不做"，ChatClient.cs:220-224；OpenMU 的 C1 01 "LeaveChatRoom" 在 XML 里有定义但运行路径不消费）。
- 真正离房都在断线上：**差异点**——OpenMU 断线走 LogOffAsync→`ChatRoom.LeaveAsync`（ChatRoom.cs:213-250），房间非空时向余员**广播 C1 01 sub1 Left**；主侧 `HandleDeparture` 明确**不广播**（原生 LogoutUser 先清槽位再 FindByName 导致广播永不触发的死链已取证，ChatServerHost.cs:1281-1306），下一条聊天经 A2 重邀路径补偿。

**判定：等价替代**（0x01/0x02 静默一致；断线退房结构一致），退房广播 = **对方独有**（参照系差异；主侧对齐 S21 原生不广播）。

### 面 7：未知码处置

- OpenMU：default 分支 LogError 后 `LogOffAsync` 断开（ChatClient.cs:246-249）。
- 主侧：default 打 `[PacketNormalUnk][Head:X]` + 21B hex 双行并**保连**（原生口径，ChatServerHost.cs:1091-1104）。

**判定：等价替代**（未知码分支形状两侧都有；宽严方向相反=主侧对齐原生，OpenMU 属参照系）。

### 面 8：票据体系（生成/校验/有效期）

- OpenMU：票据=4B（index 高字节+2 随机字节）转十进制字符串（ChatServer.cs:288-294，自注"not especially secure"）；`ChatServerAuthenticationInfo.AuthenticationRequiredUntil=Now+30s`（Interfaces/ChatServerAuthenticationInfo.cs:33）；join 时按 token 字符串匹配、过期拒、命中即从 `_registeredClients` 移除（一次性，ChatRoom.cs:172-193）；**无票据到期清扫**（未用票据留到房间被 5s 房清扫连带关掉）。
- 主侧：票据= `(Random(1000..2000)<<16)|authSlot`（ChatRoomRegistry.cs:715-720），30s 有效、5000 槽表、一次性（activeGrants）+ 越界消耗也占票（原生 N-01 怪癖，_consumedGrants）+ 10s 清扫泵到期回收（CleanupExpired，ChatRoomRegistry.cs:137-151,621-659）。

**判定：等价替代**（一次性 30s 票据+join 校验结构同构；生成算法/容量常量不判差）。票据清扫泵、越界消耗语义 = **主侧独有**（S21 原生）。

### 面 9：房间管理（容量、房主/主名、空房回收、房间数）

- OpenMU：房号池 0..65534 预填（ChatRoomManager.cs:28-35）、耗尽抛 InvalidOperationException（:46-57）；房间无成员上限；空房判定=Leave 时 Count<1 即 Close（ChatRoom.cs:246-249）+ 5s 定时器清 `AuthenticationRequiredUntil` 过期且 Count<2 的房（ChatServer.cs:351-366——还有 1 人在场的房也可能被关，属其口径）；无"主名快照"概念。
- 主侧：5000 房上限、每房 10 槽、槽名/主名快照（PrimaryNames/PrimaryStates，原生 AddUser 状态机复刻，ChatRoomRegistry.cs:506-514）、空房=Members==0 且 10s 无活动才回收（CleanupExpiredUnsafe:646-658）、房回收连带销毁仍引用它的票据（:652-657）。

**判定：等价替代**（建房/查房/空房回收/房号复用结构同构；容量常量与回收条件差异不判差）。10 人上限、主名快照、票据连带销毁 = **主侧独有**（S21 原生）；OpenMU 清扫波及在场 1 人的房 = **对方独有**（其自身口径，不作主侧判据）。

### 面 10：上游桥（注册帧 / 0xA0 / 0xA1 / 回帧 / 连接方向）

- 注册帧：主侧 `BuildRegistration`＝C1 3A、[3]=可配 UpstreamRegistrationId（默认 1）、port@4 LE、"ChatServer"@6、ServerCode 0xFFFD@56（ChatProtocol.cs:20-31；EXDS 以 u16@0x38==0xFFFD 识别 ChatServer 注册，S21-EXDataServer/src/EXDataServerOptions.cs:5-9）；OpenMU `SendHelloAsync`＝C1 3A、[3]=0x02、port@4/5 LE、"ChatServer"@6（ExDbClient.cs:89-108）。**同族同布局**。
- 0xA0 开房：OpenMU 解 names@3/13、四 ID@24/26/28/30 → CreateChatRoomAsync+RegisterClientAsync×2 → 回两帧认证（ExDbClient.cs:195-228）；主侧 TryParseRoomCreation 同偏移 → `CreateRoomForUpstream`（原生失败/回滚/零票怪癖+原生 log 族）→ **A0 双应答都尝试**（原生 sub_14000B980，ChatServerHost.cs:893-913）。回帧两侧同为 **C1 2C A0**：roomId@4、名@6/16、ID@26/28、token@32、friendToken@36、type@40（主侧 BuildAuthenticationResponse ChatProtocol.cs:126-157 ↔ OpenMU SendAuthenticationAsync ExDbClient.cs:238-274；四小服 §3.2 已登记与 IGCN FCHP_CREATE_RESULT 逐字节同构）。差异细部：OpenMU 回填 friendToken@36=对方 token、[3] 恒 1；主侧 @36 恒 0（MUDevs 原生取证：EXDS 只转发当前角色 token，回填属凭据外泄）、[3]=成功 1/失败 0。
- 0xA1 邀请：两侧同 roomId@4+名@6+ID@16/18+type@20 → 单票据回帧（主侧含房不存在/已连接/无票四分支原生文案，ChatServerHost.cs:916-997 ↔ OpenMU ReadChatRoomInvitationAsync:157-180，OpenMU 缺 type 时兜 0x57）。
- **连接方向（任务卡锚点核定）**：OpenMU=ChatServer 侧外拨 ExDB（ExDbClient.ConnectAsync 主动 Connect+10s 重试）；主侧=ChatServer 侧外拨 EXDS/JS（UpstreamConnection.RunAsync 主动 ConnectAsync，ChatServerHost.cs:694-723）。任务卡"主侧照 MUDevs 方向为 EXDS 主动连 ChatServer"的登记状态：**已被本仓 EXDS 取证撤销**——`S21-EXDataServer/src/EXDataServerOptions.cs:22-29`："Bridge direction (settled): native and rewritten ChatServer both dial OUT …（EXDataServer 连出 55980 的旧说是 unevidenced assumption，取证-E §二 2.2）"。**方向判一致**；《四小服》§四铁律 2 中"MUDevs/白熊原生线是 EXDS 主动连 ChatServer"的表述与 §3.3"上游可选连 EXDS:55981"自相矛盾，建议按下轮台账修订。

**判定：一致**（注册帧/A0/A1/C1 2C A0 全族同构；friendToken 回填与 [3] 成功位 = **对方独有**细部；主侧 JS 第二链、0xE1 响应包装、0x50 消费、0xA2 重邀推票 = **主侧独有**）。

### 面 11：接入控制与防护

- OpenMU：仅 `MaximumConnections` 总量门（默认 int.MaxValue，ChatServer.cs:296-304）。
- 主侧：ControlIPActive 精确=1 的原生白名单门（★ 2026-11-05 终版：原生 =1 就是 0x50 白名单、≠1 **全放**；重写 ≠1 拒全系有意加固非原生复刻，旧注 "0=全拒非关闸" 的原生定性作废，C8 P1-05/C9-01）+ 0x50 授权表（IpAccessManager：Allow/TouchAccepted/Revoke/Remove/Clear，授权数/连接数/Tick 三字段原生口径）+ 未认证非法头撤销授权（ChatServerHost.cs:519-535）+ MaxPacketPerSecond 每槽限流（EnforcePacketRate:1343-1367）+ 可选 MaxIpConnection（非原生加固）+ ip-control.request 运维通道（allow/revoke/clear/clear-all，逐行隔离）。

**判定：主侧独有**（整套 0x50 链与门语义为 S21 原生自有+已登记扩展；OpenMU 无此面）。OpenMU 的总量门与主侧可选 MaxIpConnection 同位，判等价替代内注记。

### 面 12：违禁词/消息过滤

两侧均无（主侧原样转发密文字节；OpenMU 原文转发；无任何词表/长度改写/过滤分支）。**判定：一致（均无此面）**。（IGCN 反编译件的 SQL BannedCharacters 属第三方参照物，不进本册。）

### 面 13：持久化（DB 触点）

- OpenMU：ChatServer 本体内存态、无 DB；Dapr 宿主从 Persistence 读 `ChatServerDefinition`（HostedServiceWrapper.cs:50-51）；好友/信件持久化在 FriendServer（Persistence context）。
- 主侧：无任何 DB 触点（主侧 20 cs 文件清单零 SQL/DB 面，S21 原生即如此；见 `S21-ChatServer/docs/函数对照/00-当前源码索引.md` 文件清单——初版误引总账"§〇"，总账无此节）。

**判定：主侧无此面**（对方配置持久化=**对方独有**参照系差异；聊天运行态两侧同为内存态）。

### 面 14：配置体系

- 主侧：`[ChatServerInfo]` 20 键（原生业务 8 + 许可观测 2 + 扩展 10），IniDocument 复刻 GetPrivateProfileIntA 前缀整数/非数值=0/引号剥离/BOM+UTF-16 解码/缺键告警（IniDocument.cs:20-157；ChatServerOptions.cs:62-144），template 与 shipped 键面有台架断言（GapRegression VerifyConfigurationSurfaceParity）。
- OpenMU：`ChatServerSettings` 强类型（Id/ServerId/MaximumConnections/ClientTimeout/两清理间隔/Endpoints，ChatServerSettings.cs:17-56）+ ExDbConnector `ChatServer.cfg` 简易 kv（ChatServerListenerPort/ExDbHost/ExDbPort/Xor32Key，Settings.cs:25-40）+ appsettings.json 只配 Serilog + Dapr 宿主 DB Definition。

**判定：等价替代**（配置=端口/超时/清理间隔/端点的键面映射；键集与格式属参照系）。键语义对照：ChatServerPortTCP↔ChatServerListenerPort、DataServerAddress/Port↔ExDbHost/ExDbPort（主侧多 JoinServer 一链）、清理间隔↔固定常量、Xor32Key↔主侧内置同钥常量。

### 面 15：日志与可观测

- 主侧：`ServerLog`（LOG/ PACKET_LOG 双流+MESSAGE_LOG，原生 `HH:mm:ss` 行格式、Latin1 落盘、非 ASCII 计数器）+ `MessageLog`（USER_LIST/Name/Room/MSG 四行块）+ runtime/status.json（分段版本缓存+内容不变跳盘+degraded 综合）+ PACKET_LOG 可选 hex 面。
- OpenMU：ILogger/Serilog（控制台+滚动文件，appsettings.json）；无聊天正文专流（正文只 Debug 行，ChatClient.cs:230-233）；Dapr 宿主 MetricsRegistry+OpenTelemetry（Host/Program.cs:24-27）；`ChatClientConnectionInfo`/ICapturedConnectionInfo+AddCaptureSink 接远程抓包面板（ChatClientConnectionInfo.cs:28-87）。

**判定：等价替代**（日志框架面）；PACKET_LOG/MESSAGE_LOG/status.json/原生行格式 = **主侧独有**（S21 原生+运维扩展）；OpenTelemetry 度量、抓包面板、管理端连接列表（GetConnectionsAsync）= **对方独有**。

### 面 16：测试与对拍件

- OpenMU：`MUnique.OpenMU.ChatServer.Tests` 3 类 26 测试——房管理（建房/唯一号/查无）、房（注册/越权 join/错票/成员列表/加入离开广播/转发/关闭事件）、客户端（认证成功/错票/二次连接/昵称槽位/加密正误/两客户端列表/Joined 包/登出），走真实 Network 管线断言线上字节。
- 主侧：SelfTest（分帧/DES 向量/DESX 回环 10 项）、IntegrationSelfTest（31 成员：端到端主机、上游注册/背压、准入矩阵）、GapRegressionSelfTest（73 成员：历轮缺口回归+原生文案族）、OriginalCompatibilityProbe（1174 行：拉起原版 exe 做 A/B 活体对拍、票据变体探测、包捕获 JSON）、PacketInspector（CaptureOnly 被动诊断）。

**判定：等价替代**（测试面同职能）；原版 A/B 活体探针/缺口回归台架 = **主侧独有**；xUnit+管线字节断言工程形态 = **对方独有**（工程形式参照系）。

### 面 17：加密对照小结

Xor3 {FC,CF,AB} 两侧同钥同用途（token+正文）；Xor32 同 32B 钥（OpenMU 经插件仅 C2S 解密方向、主侧生产仅解收方向+探针双向）；DESX（C3/C4）主侧独有、OpenMU 无。出站两侧同为明文 C1/C2（主侧 EncryptClientTransport 标注 TEST/PROBE ONLY，ChatProtocol.cs:391-405；OpenMU CreateEncryptor 恒 null）。**判定：一致**（实况加密面等价），DESX 层=主侧独有。

## 四、逐成员台账

说明：主侧 key=`文件::类::成员`（行号取自 `S21-ChatServer/docs/函数对照/00-当前源码索引.md` 并回源码复核）；OpenMU 侧按工程/类归并，行号为其源码实际行。台架 4 文件按块归并（不逐函数判差，职能对照）。判定词仅用规范词表内用词（本册实际出现六枚，未触发"差异(已登记-<ID>)"条目）。

### 4.1 ChatProtocol.cs（26 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| BuildRegistration | ExDbClient::SendHelloAsync | 一致（C1 3A+port@4+"ChatServer"@6；[3] 注册 id 与 @56 ServerCode 0xFFFD 为对端契约常量，不判差） | ChatProtocol.cs:20-31 / ExDbClient.cs:89-108 |
| TryParseRoomCreation | ExDbClient::ReadChatRoomCreationAsync | 一致（names@3/13×10B+四 ID@24/26/28/30；字节序差属对端线格式不判差） | ChatProtocol.cs:33-51 / ExDbClient.cs:195-228 |
| TryParseRoomInvitation | ExDbClient::ReadChatRoomInvitationAsync | 一致（roomId@4+名@6+ID@16/18+type@20；OpenMU 缺 type 兜 0x57） | ChatProtocol.cs:53-69 / ExDbClient.cs:157-180 |
| TryParseIpAuthorization | 无（0x50 为 MUDevs 线私有） | 主侧独有 | ChatProtocol.cs:77-111 |
| BuildIpAuthorization | 无（TEST/PROBE ONLY） | 主侧独有（台架辅助） | ChatProtocol.cs:113-124 |
| BuildAuthenticationResponse | ExDbClient::SendAuthenticationAsync | 等价替代（C1 2C A0 同布局；OpenMU 回填 friendToken@36+[3] 恒 1=对方独有细部；主侧 @36 恒 0+[3] 成败位+双应答=原生） | ChatProtocol.cs:126-157 / ExDbClient.cs:238-274 |
| BuildRoomReinvitation（A2） | 无 | 主侧独有 | ChatProtocol.cs:159-171 |
| WrapDataServerResponse（0xE1） | 无 | 主侧独有 | ChatProtocol.cs:173-199 |
| IsAuthenticationFrame | ChatClient::AuthenticateAsync 前置校验段 | 一致（C1/C2 plain+head 0x00+≥16B） | ChatProtocol.cs:209-212 / ChatClient.cs:258-276 |
| TryReadAuthentication（两重载） | ChatClient::AuthenticateAsync（MakeWord+Xor3+uint.TryParse） | 一致 | ChatProtocol.cs:218-242 / ChatClient.cs:260-278 |
| BuildAuthenticationRequest | 无（探针用） | 主侧独有（台架） | ChatProtocol.cs:244-254 |
| ReadChatMessage | ChatClient::ReadPacketAsync case4（MessageDecryptor+ExtractString） | 等价替代（长度钳制/绝对偏移=原生；OpenMU UTF8） | ChatProtocol.cs:262-275 / ChatClient.cs:225-236 |
| BuildChatMessage | 无生产对应（OpenMU 无 mint 场景） | 主侧独有（台架） | ChatProtocol.cs:280-297 |
| ForwardChatMessage | ChatRoom::SendMessageAsync+ChatClient::SendMessageAsync | 等价替代（原帧 [3] 覆写透传=原生怪癖 vs 解码重编码） | ChatProtocol.cs:304-331 / ChatRoom.cs:257-276 |
| BuildPendingChatMessage | 无（A2 待投） | 主侧独有 | ChatProtocol.cs:333-348 |
| BuildMemberUpdate | ChatClient::SendChatRoomClientUpdateAsync（Joined/Left Ref） | 一致（C1 01 sub0/1+Index@4+Name@5×10） | ChatProtocol.cs:350-360 / ChatClient.cs:139-161 |
| BuildMemberList | ChatClient::SendChatRoomClientListAsync（ChatRoomClientsRef） | 等价替代（C2 02+count@6+11B 块@8 同布局；主侧 @4 会话索引、OpenMU 留零；主侧 10 人截断） | ChatProtocol.cs:362-381 / ChatClient.cs:111-136 |
| Xor3 | ChatClient 静态 Xor3Decryptor/Encryptor（Network.Xor） | 一致（同钥 {FC,CF,AB}） | ChatProtocol.cs:383-389 / ChatClient.cs:23-35 |
| EncryptClientTransport | 无生产对应（OpenMU 出站不加密） | 主侧独有（台架） | ChatProtocol.cs:398-405 |
| DecryptClientTransport | ChatServerListener::CreateDecryptor（Xor32 插件，仅 C2S） | 一致（同 32B 钥；生产同为收向解密） | ChatProtocol.cs:407-414 / ChatServerListener.cs:66-71 |
| ReadFixedString/WriteFixedString | Network 的 ExtractString/WriteString 扩展 | 等价替代（Latin1 字节保持 vs UTF8=参照系） | ChatProtocol.cs:416-433 |
| GetHeadCodeOffset | Network/Connection 分帧头族 | 一致 | ChatProtocol.cs:435-448 |
| RoomCreationRequest/RoomInvitationRequest（2 record） | （ExDbClient 局部 Extract 闭包） | 等价替代 | ChatProtocol.cs:451-465 |

### 4.2 ChatRoomRegistry.cs（39 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| 常量 MaximumRooms=5000/MaximumMembersPerRoom=10/MaximumAuthenticationGrants=5000 | ChatRoomManager 号池 0..65534、房间无上限 | 等价替代（常量差不判；10 人上限=主侧原生） | ChatRoomRegistry.cs:63-65 / ChatRoomManager.cs:28-35 |
| NativeInfo/NativeWarn/LogCollector | 无（原生表原语日志族缝） | 主侧独有 | ChatRoomRegistry.cs:74-75,108-135 |
| RoomCount/PendingGrantCount/ActiveGrantCount | 无（status 投影） | 主侧独有 | ChatRoomRegistry.cs:87-100 |
| CleanupExpired | ChatServer::ClientCleanupUnusedRooms（房面）；票据到期清扫 OpenMU 无 | 等价替代（空房面）+主侧独有（票据 30s 清扫） | ChatRoomRegistry.cs:137-151,621-659 / ChatServer.cs:351-366 |
| CreateRoom（TEST） | ChatRoomManager::CreateChatRoom | 等价替代 | ChatRoomRegistry.cs:155-169 / ChatRoomManager.cs:46-57 |
| CreateRoomWithGrants（TEST，事务回滚） | （ExDbClient 两步注册，无回滚） | 等价替代 | ChatRoomRegistry.cs:173-200 / ExDbClient.cs:215-227 |
| CreateRoomForUpstream | 同上（A0 生产路径） | 等价替代（原生失败/回滚/零票怪癖+log 族=主侧独有细部） | ChatRoomRegistry.cs:212-276 |
| Register | ChatServer::RegisterClientAsync+ChatRoom::RegisterClient | 等价替代（OpenMU 房查无抛异常；主侧 typed 分支） | ChatRoomRegistry.cs:278-295 / ChatServer.cs:114-129、ChatRoom.cs:76-91 |
| RemoveRoom/RevokeGrant（TEST） | ChatRoomManager::OnChatRoomClosed | 等价替代 | ChatRoomRegistry.cs:299-323 / ChatRoomManager.cs:71-77 |
| TryCreateReinvite（A2 一次性+150B 待投） | 无 | 主侧独有 | ChatRoomRegistry.cs:325-399 |
| TryJoin | ChatRoom::TryJoinAsync | 等价替代（一次性票+30s 窗+广播顺序同构；主侧原生失败分支/越界消耗票） | ChatRoomRegistry.cs:409-525 / ChatRoom.cs:155-206 |
| Leave | ChatRoom::LeaveAsync | 等价替代（空房即时关闭 vs 10s 清扫=参照系） | ChatRoomRegistry.cs:527-567 / ChatRoom.cs:213-250 |
| GetMembers/RoomExists/GetSlotNames/SnapshotRooms/RoomView | ChatRoom::ConnectedClients | 等价替代（主侧为 status 房维度投影） | ChatRoomRegistry.cs:569-619 |
| CreateRoomUnsafe/RegisterUnsafe/RemoveGrantUnsafe/RemoveRoomUnsafe/CleanupExpiredUnsafe（5 私有） | （对应 Manager/Room 内部） | 等价替代 | ChatRoomRegistry.cs:661-768 |
| AuthenticationGrant/PendingChatMessage/ChatRoomMember/JoinResult/LeaveResult/JoinFailure（6 record/enum） | ChatServerAuthenticationInfo+ChatRoom 内态 | 等价替代 | ChatRoomRegistry.cs:17-47,770-778 / Interfaces/ChatServerAuthenticationInfo.cs:25-70 |
| MemberAlreadyConnectedException/AuthTableFullException | 无（typed 分支防文案匹配） | 主侧独有 | ChatRoomRegistry.cs:54-59 |

### 4.3 ChatServerHost.cs（35 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| .ctor（seams 装配） | ChatServer::.ctor | 等价替代 | ChatServerHost.cs:83-94 / ChatServer.cs:52-60 |
| RunAsync（监听+accept 循环+关停） | ChatServer::StartAsync+ChatServerListener::Start | 等价替代 | ChatServerHost.cs:124-283 / ChatServer.cs:146-175 |
| TrackClient/TrackClientTask/ObserveClientTaskAsync | ChatServer::ChatClientAcceptedAsync（事件装配段） | 等价替代 | ChatServerHost.cs:285-376 / ChatServer.cs:306-312 |
| AllocateClientSlot/ReleaseClientSlot（0..9999+10s 隔离） | 无（无槽位池/回收池） | 主侧独有（原生 sub_140016A90/14000C8B0） | ChatServerHost.cs:300-344 |
| HandleAcceptedClientAsync（IP 门序+表满+槽分配+收循环+分型审计） | ChatClientAcceptingAsync（仅 MaximumConnections 门） | 等价替代（受理+上限）内含主侧独有 IP 准入 | ChatServerHost.cs:378-563 / ChatServer.cs:296-304 |
| ReceiveLoopAsync（headroom/DESX/Xor32/限流/派发） | Connection 收包+ChatClient::ReadPacketAsync | 等价替代 | ChatServerHost.cs:566-691 / ChatClient.cs:200-251 |
| StartUpstreams（EXDS+JS 双链） | ExDbConnector Program 装 ExDbClient（单链） | 等价替代（上游桥）+主侧独有（JS 第二链） | ChatServerHost.cs:694-723 / ExDbConnector/Program.cs:61-64 |
| NativeTruncateRegistrationPort/NativeTruncatePort | 无（原生 WORD 截断语义复刻） | 主侧独有 | ChatServerHost.cs:730-746 |
| CleanupLoopAsync（10s 泵+degraded） | ClientCleanupUnusedRooms（5s Timer） | 等价替代 | ChatServerHost.cs:748-789 / ChatServer.cs:351-366 |
| IdleLoopAsync（1s：待投+30s 回收+status 节流） | ClientCleanupInactiveClients（60s Timer） | 等价替代 | ChatServerHost.cs:791-862 / ChatServer.cs:325-349 |
| HandleUpstreamPacketAsync（0x50/0xA0/0xA1/0x00/兜底） | ExDbClient::ExDbPacketReceivedAsync（0xA0/0xA1/兜底） | 等价替代（主侧多 0x50/E1/注册 ACK 分支=主侧独有） | ChatServerHost.cs:864-1013 / ExDbClient.cs:114-145 |
| SendDataServerResponseAsync/TrySendDataServerResponseAsync（E1 包装+双应答容错） | ExDbClient::SendAuthenticationAsync（直发） | 等价替代 | ChatServerHost.cs:1015-1048 / ExDbClient.cs:250-274 |
| HandleClientFrameAsync（0x00/01/02/04/05/default 保连） | ChatClient::ReadPacketAsync switch（default 断开） | 等价替代 | ChatServerHost.cs:1050-1106 / ChatClient.cs:200-251 |
| AuthenticateClientAsync（一次性认证+成员面+待投） | ChatClient::AuthenticateAsync+ChatRoom::TryJoinAsync | 等价替代（拒绝二次认证=加固，原生会孤儿房间） | ChatServerHost.cs:1108-1197 |
| BroadcastChatAsync（转发+A2 重邀+MESSAGE_LOG） | ChatRoom::SendMessageAsync | 等价替代（A2/待投=主侧独有） | ChatServerHost.cs:1199-1279 / ChatRoom.cs:257-276 |
| HandleDeparture（断线不广播退房=原生） | ChatClient::LogOffAsync→ChatRoom::LeaveAsync（广播 Left） | 等价替代（退房广播=对方独有细部） | ChatServerHost.cs:1281-1306 / ChatRoom.cs:213-250 |
| SendToMembersAsync | ChatRoom::SendChatRoomClientUpdateAsync 循环 | 等价替代 | ChatServerHost.cs:1308-1333 / ChatRoom.cs:278-284 |
| ReportClientSendFailure | 无（WSASend 失败行=原生） | 主侧独有 | ChatServerHost.cs:1340-1341 |
| EnforcePacketRate | 无（限流） | 主侧独有（原生 MaxPacketPerSecond） | ChatServerHost.cs:1343-1367 |
| DecrementIp | 无 | 主侧独有 | ChatServerHost.cs:1369-1382 |
| ProcessIpControlRequest/ApplyIpControlLine | 无（ip-control 运维通道） | 主侧独有 | ChatServerHost.cs:1387-1492 |
| WriteStatus/BuildStatusPayload/CachedConnectionsJson/CachedIpAccessJson/CachedRoomsJson | 无（status.json 投影） | 主侧独有 | ChatServerHost.cs:1502-1758 |
| DisposeAsync | ChatServer::ShutdownAsync+Dispose | 等价替代 | ChatServerHost.cs:1760-1788 / ChatServer.cs:199-246 |

### 4.4 ClientSession.cs（26 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| .ctor/Id/Client/Decoder | ChatClient::.ctor | 等价替代 | ClientSession.cs:24-36 / ChatClient.cs:49-59 |
| PendingChat | 无（待投消息） | 主侧独有 | ClientSession.cs:44 |
| RemoteAddress/RemoteEndPoint | （IConnection.EndPoint） | 一致 | ClientSession.cs:46-48 |
| RateWindowStartedUtc/PacketsInWindow | 无（限流窗） | 主侧独有 | ClientSession.cs:50-52 |
| LastKeepAliveUtc | IChatClient::LastActivity（ChatClient.cs:80） | 等价替代（刷新触发面：OpenMU 任意 C1 vs 主侧认证后 0x05=原生） | ClientSession.cs:54 |
| RequestedRoom/RequestedName/RoomMemberIndex/AuthenticationToken | ChatClient._room/Index/Nickname/AuthenticationToken | 一致 | ClientSession.cs:56-62 / ChatClient.cs:67-77 |
| Disposed/Faulted | （连接态） | 等价替代 | ClientSession.cs:66-69 |
| SendOverflow/SendFailed seams | 无（Type1/2/4 溢出与 WSASend 失败行=原生） | 主侧独有 | ClientSession.cs:78-86 |
| TryMarkIdleClosed | 无（回收互斥） | 主侧独有 | ClientSession.cs:88 |
| SendAsync（单写队列+0x40000 门+Type4 丢弃保连） | ChatClient::SendMessageAsync（直发无门） | 等价替代（队列/溢出门=主侧原生） | ClientSession.cs:95-125 / ChatClient.cs:88-108 |
| ReportOverflow/TryFault/PumpAsync/GetSocketError/TryShutdown | Connection.DisconnectAsync 路径 | 等价替代 | ClientSession.cs:127-224 |
| Dispose | ChatClient::LogOffAsync（幂等） | 等价替代 | ClientSession.cs:226-247 / ChatClient.cs:164-187 |

### 4.5 ChatDesx.cs（11 成员）——OpenMU 全无 C3/C4/DESX 面

全部判**主侧独有**（S21 原生 DESX 层，ChatServerHost.cs:623-632 生产调用）：DesEncryptBlock×2 / DesDecryptBlock×2 / EncryptBlocks / DecryptBlocks / WrapClientFrame（探针+台架用）/ TryUnwrap（生产解封，ChatDesx.cs:151-227）/ CreateDes / EnsureBlockMultiple / XorWhitening。证据：ChatDesx.cs:11-258；OpenMU 侧最近似物仅 Xor32 插件（ConfigurableNetworkEncryptionPlugIn.cs:28-54）。

### 4.6 ChatPacketStreamDecoder.cs（15 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| 构造/Append/EnsureCapacity/TryRead（跨 recv 累积+C1..C4+尺寸门） | Network/Connection（PacketPipeReaderBase）分帧段 | 等价替代（OpenMU 收包拷 0xFF 固定缓冲=其口径） | ChatPacketStreamDecoder.cs:24-226 / Network/Connection.cs:25 |
| InvalidHeaderRejected/LastInvalidHeader/LastRejected* /TryTakeSizeRejection/Overflow*（诊断+原生 [1]/[2] 行） | 无 | 主侧独有（原生拒绝行族） | ChatPacketStreamDecoder.cs:19-90 |
| BufferedBytes | 无 | 主侧独有（台架诊断） | ChatPacketStreamDecoder.cs:37 |

### 4.7 UpstreamConnection.cs（17 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| RunAsync（外拨+10s 重连+注册帧） | ExDbClient::ConnectAsync（外拨+10s 重试） | 一致（方向/重连/注册动作同构；方向锚点见 §三 面 10） | UpstreamConnection.cs:47-157 / ExDbClient.cs:63-87 |
| SendAsync（0x80000 有界+溢出 Type1/2） | ExDbClient 经 Connection.SendAsync（无界） | 等价替代（有界队列=主侧原生） | UpstreamConnection.cs:159-202 |
| ReportLinkFailure（原生错误码行+一次性 intro） | （LogWarning 一行） | 等价替代 | UpstreamConnection.cs:209-231 / ExDbClient.cs:71-77 |
| ReceiveLoopAsync（0x80000 解码+尺寸/头错误行+handler 容错） | Connection PacketReceived→ExDbPacketReceivedAsync | 等价替代 | UpstreamConnection.cs:233-325 / ExDbClient.cs:114-145 |
| DisposeAsync | ExDbClient::DisconnectAsync | 等价替代 | UpstreamConnection.cs:327-370 / ExDbClient.cs:55-61 |
| OutboundPump（7 成员：Start/TryEnqueue/PumpAsync/ReportFailure/RequestStop/WaitForStop/PendingBytes） | 无（单写泵） | 主侧独有 | UpstreamConnection.cs:372-530 |
| LinkClosedException | 无（typed） | 主侧独有 | UpstreamConnection.cs:534 |

### 4.8 ChatServerOptions.cs（24 成员）

| 主侧成员 | OpenMU 对应 | 判定 | 证据 |
|---|---|---|---|
| ListenPort（ChatServerPortTCP）/ChatServerPort | ChatServer.cfg ChatServerListenerPort（+ExDbConnector Program 缺省 55980） | 一致（55980/55906 常量不判） | ChatServerOptions.cs:15-16,124-125 / ExDbConnector/Program.cs:50 |
| DataServerAddress/Port、JoinServerAddress/Port | ChatServer.cfg ExDbHost/ExDbPort（单上游 55906） | 等价替代（JS 第二链=主侧独有；对端口语义随自家栈） | ChatServerOptions.cs:17-20 / ExDbConnector/Program.cs:51-52 |
| EnforceIpConnectionLimit/MaxIpConnection/MaxPacketPerSecond | 无 | 主侧独有 | ChatServerOptions.cs:22-24 |
| ControlIpActive/ControlIpActiveRaw/ControlIpDisabledAllowsAll/ControlIpFallbackAllow | 无（0x50 门族） | 主侧独有 | ChatServerOptions.cs:25-44 |
| NewLicenseServer/EuropeLicenseServer | 无（原生观测键，只读不握手） | 主侧独有 | ChatServerOptions.cs:48-49 |
| CaptureOnly/EnableUpstreamConnections/UpstreamRegistrationId/WrapDataServerResponses | 无 | 主侧独有（运维扩展） | ChatServerOptions.cs:50-53 |
| LegacyLogFormat/EnablePacketLog/MaximumPacketSize/Warnings | 无 | 主侧独有 | ChatServerOptions.cs:57-60 |
| Load（+NativeKeys 缺键告警） | ExDbConnector Program.Main 装配段+Dapr ConvertToSettings | 等价替代（配置装配） | ChatServerOptions.cs:62-144 / ChatServerDefinitionExtensions.cs:22-43 |

### 4.9 IniDocument.cs（8 成员）

Load/ReadDecodedLines/CleanValue/Has/KeyCount/Get/GetInt32/GetBoolean ↔ ExDbConnector `Settings::.ctor`（简易等号 kv，跳 # 注释）。**判定：等价替代**；GetPrivateProfileIntA 前缀语义、BOM/UTF-16 解码、引号/行内注释容差 = **主侧独有**（原生词法复刻+容差注记）。证据：IniDocument.cs:9-157 / ExDbConnector/Settings.cs:25-45。

### 4.10 IpAccessManager.cs（10 成员）

IpAccessEntry/Version/Count/Allow/TouchAccepted/IsAllowed/Revoke/Remove/Clear/Snapshot ↔ OpenMU **无对应**（仅 MaximumConnections 总量门）。**判定：主侧独有**（0x50 准入表，三计数字段原生口径）。证据：IpAccessManager.cs:11-146 / ChatServer.cs:296-304。

### 4.11 ServerLog.cs（13 成员）与 MessageLog.cs（6 成员）

- ServerLog：.ctor/Info/Warn/LegacyNonAsciiLines/PacketEnabled/Packet/Chat/Write/HasCharAboveLatin1/EnsureWriterUnsafe/CloseWriterUnsafe/Open/Dispose ↔ Serilog（appsettings.json 控制台+滚动文件，ExDbConnector/Program.cs:33-43）。**判定：等价替代**（日志装配/落盘/换日）；原生行格式、Latin1 落盘、PACKET_LOG 双流、非 ASCII 计数 = **主侧独有**。
- MessageLog：.ctor/WriteChat/EnsureWriterUnsafe/CloseWriterUnsafe/OpenUnsafe/Dispose（MESSAGE_LOG 四行块，USER_LIST 十槽）↔ **无对应**（OpenMU 聊天正文只 Debug 行）。**判定：主侧独有**（S21 原生 MESSAGE_LOG 族）。
- 证据：ServerLog.cs:27-229；MessageLog.cs:15-151；OpenMU ChatClient.cs:230-233、ExDbConnector/appsettings.json。

### 4.12 PacketInspector.cs（3 成员）

InspectAsync/InspectJoin/InspectChat（CaptureOnly 被动诊断面）↔ OpenMU `ChatClientConnectionInfo::AddCaptureSink/RemoveCaptureSink`（接 Network.Analyzer 远程抓包面板）。**判定：等价替代**（诊断/抓包面同职能、形态不同=参照系）。证据：PacketInspector.cs:7-64 / ChatClientConnectionInfo.cs:79-83。

### 4.13 CrashDump.cs（7 成员）/ SessionCloseException.cs（1 类型）

InstallNativeFilter/OnNativeUnhandledException/TryWrite×2/NativeDumpType/Win32 导入（MiniDumpWriteDump 0x10|0x40）↔ OpenMU **无对应**；SessionCloseException（原生"关 socket 不封 IP"语义型异常）↔ 无。**判定：主侧独有**。证据：CrashDump.cs:14-142；SessionCloseException.cs:3。

### 4.14 Program.cs（8 成员）

Main/RunAsync/GetStringArgument/GetInt32Argument/IsIntegerLiteral/MonitorStopRequestAsync/TryDelete/WriteFatalStatus ↔ ExDbConnector `Program::Main`（装配+控制台保活）+ Dapr Host `Program`（顶层语句装配）。**判定：等价替代**（进程装配）；CLI 台架开关/stop.request/status.fatal = **主侧独有**；Dapr 服务发现/等库启动/度量注册 = **对方独有**。证据：Program.cs:8-243 / ExDbConnector/Program.cs:30-78、Host/Program.cs:15-35。

### 4.15 MuServer.ChatServer.csproj / ChatServer.ini / ChatServer.ini.template

- csproj（Exe+win-x64+引用 Common MuServer.Protocol+ini 拷贝规则）↔ MUnique.OpenMU.ChatServer.csproj（类库）+ChatServer.Host.csproj+ChatServer.ExDbConnector.csproj。**判定：等价替代**（工程形态：单可执行 vs 类库+双宿主）。
- ini/template（[ChatServerInfo] 18 键+注释双轨说明）↔ ChatServer.cfg（4 键）+appsettings.json（Serilog）+DB ChatServerDefinition。**判定：等价替代**（键面参照系，见 §三 面 14）。

### 4.16 台架四件（归并块，均**主侧独有**职能面）

| 主侧文件 | 规模 | OpenMU 对应 | 判定 | 摘要 |
|---|---|---|---|---|
| SelfTest.cs | 317 行/11 成员 | tests/…Tests 的分帧/加密覆盖部分 | 等价替代（测试面） | C1..C4 分帧、DES FIPS 向量、DESX 回环/拒绝、聊天流解码器 |
| IntegrationSelfTest.cs | 1,540 行/31 成员 | 同上（端到端部分） | 等价替代（测试面） | 端到端主机、上游注册/背压、准入矩阵、监听口截断、接收积压 |
| GapRegressionSelfTest.cs | 2,145 行/73 成员 | 无对应（缺口回归台架） | 主侧独有 | 历轮缺口修复回归+原生 log 族/门语义/ini 词法断言 |
| OriginalCompatibilityProbe.cs | 1,174 行/69 成员 | 无对应（原版 A/B 活体对拍） | 主侧独有 | 拉起原版 exe 双客户端 A/B、票据变体发现、A0 失败路径、捕获 JSON |
| （OpenMU tests 3 类 26 测试） | 665 行 | —— | 对方独有（工程形态） | xUnit+真实管线字节断言（ChatClientTests/ChatRoomTests/ChatRoomManagerTests） |

### 4.17 附：OpenMU 侧去向归并（按类）

| OpenMU 类（成员数） | 主侧去向 | 判定 |
|---|---|---|
| ChatServer.ChatServer（28） | ChatServerHost+Program | 等价替代为主；GetConnectionsAsync/ServerState/RaisePropertyChanged/Description/Id/ConfigurationId（管理面/属性通知）= **主侧无此面**（对方独有） |
| ChatServer.ChatRoom（12）/ChatRoomManager（4）/ChatRoomClosedEventArgs（2） | ChatRoomRegistry | 等价替代（事件/事件参形态=架构参照系） |
| ChatServer.ChatClient（11）/IChatClient（8+enum） | ClientSession+ChatServerHost 派发 | 等价替代（接口抽象=架构参照系） |
| ChatServer.ChatServerListener（3）/ChatServerEndpoint（2）/ChatServerSettings（8） | ChatServerHost 监听段+ChatServerOptions | 等价替代（按版本解密器插件=对方独有） |
| ChatServer.ChatClientConnectionInfo（12） | 无对应（抓包管理面） | **主侧无此面**（对方独有） |
| ExDbConnector.ExDbClient（8） | UpstreamConnection+ChatProtocol+HandleUpstreamPacketAsync | 等价替代 |
| ExDbConnector.Program/Settings/ConfigurableNetworkEncryptionPlugIn（5） | Program/IniDocument/ChatProtocol.Xor32 | 等价替代 |
| Dapr.Host 四件（Controller/Wrapper/Extensions/Program） | 无对应 | **主侧无此面**（对方独有：HTTP API/DB 配置/度量） |
| Interfaces.IChatServer/ChatServerAuthenticationInfo/IFriendServer | （跨服走桥帧，无进程内接口） | **主侧无此面**（对方独有架构面）；票据 DTO 语义=等价替代（AuthenticationGrant） |
| FriendServer::CreateChatRoomAsync/InviteFriendToChatRoomAsync（聊天段） | （EXDS 0xA0/A1 承载同业务） | 等价替代（承载面参照系） |

## 五、差异账

### A. `差异(新)` —— **0 条**

本轮未发现任何"主侧相对 S21 原生缺失/走样、且 OpenMU 可佐证"的新缺口候选。OpenMU 与主侧的全部行为分叉（下表）都落在"参照系差异（对方独有，可选增强）"或"主侧独有（S21 原生自有/已登记运维扩展）"两栏，不进缺口分母。

### B. 对方独有（参照系差异；可选增强，不进缺口分母）

| # | 项 | OpenMU 证据 | 主侧现状 |
|---|---|---|---|
| B1 | 三宿主形态：Dapr 泛型主机+HTTP API（RegisterClientAsync/CreateChatRoomAsync）+DB 配置（ChatServerDefinition）+OpenTelemetry 度量 | Host/Program.cs:24-35、ChatServerController.cs:28-53、ChatServerHostedServiceWrapper.cs:39-53 | 单一控制台；跨服走桥帧 |
| B2 | 进程内 IChatServer/IFriendServer 分工：好友服直调开房+注册、IFriendNotifier 回 GS | FriendServer.cs:160-205、ChatRequestAction.cs:22-33、GameServer.cs:388 | 同业务由 EXDS 0xA0/A1/C1 2C A0 承载 |
| B3 | 按客户端版本插拔解密器（INetworkEncryptionFactoryPlugIn+哨兵版本 255.255） | ChatServerListener.cs:66-71、ConfigurableNetworkEncryptionPlugIn.cs:37-44 | 固定原生加密序（Xor32→DESX→Xor3） |
| B4 | C1 2C A0 回填 friendToken@36=对方 token、[3] 恒 1 | ExDbClient.cs:250-274 | 主侧 @36 恒 0+[3] 成败位（MUDevs 原生取证，ChatProtocol.cs:146-156） |
| B5 | 断线退房向余员广播 C1 01 sub1 Left | ChatRoom.cs:213-250 | 原生不广播（HandleDeparture 取证注记） |
| B6 | 未知头断开（default→LogOff） | ChatClient.cs:246-249 | 保连+双行日志（原生） |
| B7 | 认证失败三路全部断开 | ChatClient.cs:258-287 | 保连可重试（原生） |
| B8 | 管理面：GetConnectionsAsync/抓包 sink/ServerState 属性通知 | ChatServer.cs:100-111、ChatClientConnectionInfo.cs | status.json 投影替代（无远程管理协议） |
| B9 | 房清扫条件含"认证过期且 Count<2"（可波及在场 1 人的房） | ChatServer.cs:351-366 | 仅空房（Members==0）10s 清扫 |
| B10 | xUnit 测试工程（3 类 26 测试，真实管线字节断言） | tests/MUnique.OpenMU.ChatServer.Tests | 自检/集成/缺口回归/原版探针台架 |

### C. 主侧独有（S21 原生自有 + 已登记运维扩展；不算缺口）

0x50 IP 准入链（授权表/精确=1 门/撤销/ip-control.request）、MaxPacketPerSecond 限流、可选 MaxIpConnection、DESX C3/C4 层与 9216/2048 尺寸门、A2 一次性重邀+1..150B 待投、票据 5000 槽/30s 清扫泵/越界消耗、房间 5000/10 槽/主名快照、EXDS+JS 双上游与 0xE1 包装、有界待发队列与溢出 Type1/2/4、槽位 0..9999+10s 隔离、LOG/PACKET_LOG/MESSAGE_LOG 三族+原生行格式、status.json/stop.request/CLI/崩溃转储、原版 A/B 探针与缺口回归台架。逐条证据见 §四各行；其中属"原生语义复刻"的均有 sub_ 取证注记，属运维扩展的已登记于总账 §2.1/§5.3。

### D. 锚点核定与对既有登记的反馈

1. **连接方向（任务卡锚点）**：任务卡写"主侧照 MUDevs 方向为 EXDS 主动连 ChatServer（已知方向差异）"。核定结果：该"方向差异"登记**已被本仓 EXDS 取证撤销**——`S21-EXDataServer/src/EXDataServerOptions.cs:22-29` 明载"native and rewritten ChatServer both dial OUT and connect INTO EXDataServer's listener…（EXDataServer 连出 55980 的旧说是 unevidenced assumption，取证-E §二 2.2）"。两侧均为 ChatServer 主动外拨，**判一致**；建议下轮修订《四小服》§四铁律 2 与 §四表格中"MUDevs/白熊原生线 EXDS→ChatServer 主动（ChatBridge）"及"连接方向两族相反"的表述（其 §3.3 白熊行"上游可选连 EXDS:55981"与铁律自相矛盾，源码 `S21-ChatServer/src/ChatServerHost.cs:694-723` 亦为外拨）。
2. 四小服 §3.2 已登记条目（C1 0x3A+[3]=0x02+"ChatServer"；0xA0/0xA1 回 C1 2C A0 token@32/@36 同构；55980/55906）本轮逐项回源核实**全部成立**，并补充：主侧 [3] 为可配 UpstreamRegistrationId（默认 1，MUDevs 原生=1；OpenMU 硬编码 0x02——码值不判差）、主侧注册帧 @56 另携 ServerCode 0xFFFD 供 EXDS 识别（EXDataServerOptions.cs:5-9）。
3. 主侧 A0 双应答、失败回滚、零票怪癖等经原生伪码取证（NATIVE-QUIRK 注记，ChatRoomRegistry.cs:202-276），OpenMU 侧无对应行为，不构成对齐参照。

## 六、结论

### 6.1 一致点（全族同构）

1. 客户端协议族四码同构：0x00 认证（房号@4+10B Xor3 票据@6+atoi）、0x04 聊天（sender@3+len@4+Xor3 正文）、0x05 保活、0x01/0x02 静默忽略——解析语义逐字段一致（§三 面 3/4/5/6）。
2. 下行三帧同布局：C1 01 sub0/1 成员加入/离开（Index@4+Name@5×10）、C2 02 成员列表（count@6+11B 块@8）、C1 04 转发帧。
3. 上游桥全族同构：C1 3A 注册帧（port@4+"ChatServer"@6）、0xA0 开房/0xA1 邀请解析偏移、C1 2C A0 票据回帧（roomId@4/名@6,16/ID@26,28/token@32/type@40）、断线 10s 重连（§三 面 10）。
4. 业务链同构："开房→双票据→客户端凭票进房→房内转发→空房回收"与"好友聊天→邀请→票据下发"两代承载等价（§二 2.3）。
5. 一次性 30s 票据+join 校验、Xor3/Xor32 同钥、出站明文 C1/C2、单端口 55980 客户端监听。
6. 连接方向一致（均为 ChatServer 主动外拨；旧方向差异登记已撤销，§五 D1）。

### 6.2 对方独有（参照系差异，可选增强）

Dapr 宿主+HTTP API+DB 配置+度量（B1）、进程内 FriendServer→IChatServer 分工（B2）、按版本解密器插件（B3）、friendToken 回填与恒 1 成功位（B4）、断线退房广播（B5）、未知头/认证失败断开（B6/B7）、管理面/抓包面板（B8）、房清扫波及在场房（B9）、xUnit 测试工程（B10）。共 **10 项**；无一是主侧缺失的标准协议面。

### 6.3 主侧独有（S21 原生自有+已登记运维扩展）

0x50 准入链、限流、DESX/C3C4、尺寸门与分帧细部（[1]/[2] 行、size<3 等待）、A2 重邀+待投、票据/房间容量与清扫泵、主名快照、双上游+0xE1、有界队列+溢出 Type 族、槽位池+隔离、三日志族+原生格式、status/stop/CLI/崩溃转储、原版 A/B 探针与三台架。共 **13 组**，逐条见 §五 C。

### 6.4 主侧无此面

仅对方架构面，均定性参照系差异：Dapr 宿主/HTTP API/DB 配置持久化（面 1/13）、进程内 IChatServer/IFriendServer 接口（§二 2.3）、远程抓包面板与管理端连接列表（B8）、按版本多端点并行接入（B3）。共 **4 面**。

### 6.5 参照价值与建议

1. OpenMU 的 `ChatServerPackets.xml` 声明式封包定义（7 封包+结构，含方向/触发时机文案）可作主侧帧布局的**可读规格书**；其 tests 的管线字节断言思路可借鉴到未来 xUnit 化（工程形式，非缺口）。
2. OpenMU FriendServer→IChatServer 的进程内分工印证：聊天室开房的业务源=好友系统，主侧经 EXDS 桥承载同链，两侧互为佐证，无需搬运。
3. 无需从 OpenMU 搬运任何协议面；§五 B 全部为可选增强备查。唯一值得跟进的是 §五 D1 的既有登记修订建议（方向表述）与 D2 的补充登记建议（注册帧 @56=0xFFFD 细节）。

---

**执行摘要**：主侧 23 文件/10,760 行 cs/432 成员 vs OpenMU 20 cs/2,128 行（本体 1,366+ExDbConnector 537+Dapr 225）+测试 665 行 26 测试；台账 §四 覆盖主侧 23 文件全部（生产逐成员 16 块+台架归并 4 块+工程/配置 3 块）与 OpenMU 侧 10 类+桥+宿主+接口去向。判定分布：一致 12、等价替代 50+、对方独有 10 项（参照系差异）、主侧独有 13 组、主侧无此面 4 面、**差异(新) 0 条**；另核定锚点更正 1 条（连接方向登记已撤销，两侧同为外拨）。
