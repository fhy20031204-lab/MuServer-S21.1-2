# ChatServer 多季对比 · IGCN 近季反编译件 分册

> 日期:2026-11-03。主侧 = 本仓 S21 .NET 8 重写 `S21-ChatServer/src`（下称主侧，路径均相对仓根 `E:\MU单机\S20S21服务端逆向`）；对手侧 = `E:\IGCN S21\参考-IGCN-ChatServer` 的 **IGC.ChatServer 17.2.2.1** dnspy 反编译 C#（.NET 4.8 WinForms，下称 IGCN，路径相对该根）。注释库 `_函数对照表\`（00-架构总览 §10 反编译残缺清单、02-校验报告 512/512）只作定位线索，全部判定已回源码逐行核对。全程只读，未改任何源码。
> 判定词只准用:`一致` / `等价替代` / `差异(已登记-<ID>)` / `差异(新)` / `对方独有` / `主侧独有` / `主侧无此面`；内码、码值、帧长差一律不作判差依据。

## 一、语料规模

| 侧 | 文件 | 行数 | 函数/成员 | 备注 |
|---|---|---:|---:|---|
| 主侧 | 23 文件 = 20 .cs + `MuServer.ChatServer.csproj` + `ChatServer.ini` + `ChatServer.ini.template` | 10,879（cs 10,760） | 432 Roslyn 成员（`S21-ChatServer/docs/函数对照/00-当前源码索引.md` 口径） | 生产 16 cs ≈ 5,584 行 + 台架/对拍 4 cs（SelfTest/IntegrationSelfTest/GapRegressionSelfTest/OriginalCompatibilityProbe）5,176 行；成员数≠原版函数数 |
| IGCN | 65 .cs（ChatServer 27 / Authenticator 10 / Utilities 3 / IniParser 18 / ToolsAuthServer 1 / 根级 Common 6） | 6,517（2857/698/475/1632/22/833） | 512 函数 / 84 类型 / 267 字段（`_函数对照表/02-校验报告.md:9-16`，100% 注释） | 反编译残缺 1 函数；未接线死代码面 ≈2,100 行（见下） |

- IGCN 反编译残缺：`ChatServer/ChatServerProtocol.cs:125-143` `ClientLogin` 方法体丢失（dnspy 异常注释占位）——登录消费票据路径只剩签名与结构。
- IGCN 未接线死代码（架构总览 §10 清单 8 项，本轮全部复核成立）：`IOCP.Start` 空壳无调用、`IOCP.ChatServer/ExDB` 静态字段无赋值（`ChatServer/IOCP.cs:15-22,39-41`，grep 全仓无赋值点）、`ProcessReceive` 解包后丢弃（`IOCP.cs:161-172`）、`Authenticator.Main.Initiate` 无调用点（`Authenticator/Main.cs:12`）、`SQL.Start`（`ChatServer/SQL.cs:88`）、`Database.InitLogsClearTimer`（`ChatServer/Database.cs:9`）、主动断开不重连（`IOCP.cs:56-65`）、构造流程未建 IOCP（`Form_Main.cs:14-29`）。另有定义未用：`Packets.cs:200-245` `PMSG_CHAT_CLIENTLIST_COUNT/CHAT_CLIENTLIST/CHAT_ADDPARTICIPANT`、`Database.CharacterBanned`（`Database.cs:66-77`）、`Language` 10 串中 4 串（`Language.cs:11-29`）。**这份反编译件只能当协议/结构对照，不是可运行服务端。**
- 主侧无死代码面；台架 5,176 行为有意测试/对拍入口（`Program.cs:27-42` 三开关），不计入业务覆盖。

## 二、结构对比

| 块 | 主侧 | IGCN | 判定 |
|---|---|---|---|
| 项目骨架 | 单项目控制台 `MuServer.ChatServer.csproj:1-15`（net8.0/win-x64，仅依赖 MuServer.Protocol） | 5 组工程：主体 + Authenticator + Utilities + IniParser（第三方库）+ ToolsAuthServer（仅剩 `Models/ErrorCodes.cs`，服务端本体不在盘）；.NET 4.8 WinForms x64（`Properties/AssemblyInfo.cs:8-13`） | 等价替代 |
| 入口与宿主 | `Program.cs:8-22` 控制台 async Main + 三异常钩子 + `CrashDump.InstallNativeFilter` | `ChatServer/Program.cs:13-25` `[STAThread]` + `Application.Run(new Form_Main())` + en-US 文化强制；装配在 Form 构造（`Form_Main.cs:14-29`：Configs/ProhibitedWords/Language/SQL.Init/ChatManager.Initialize/Logger） | 等价替代（装配职责同构）；GUI 面见 §六 |
| 线程模型 | 全 async/await；`PeriodicTimer` 1s 空闲泵 + 10s 清扫泵（`ChatServerHost.cs:748-862`）；每连接收/发两任务 | UI 线程 + 线程池阻塞收（每连接占 1 线程，`Utilities/Network/IOCPManager.cs:84-152`）+ System.Timers.Timer ×5（10s 房清扫 `ChatManager.cs:15-18`、10s 连接清扫 `IOCPManager.cs:36-48`、1s 日志 `Logger.cs:37-49`、300ms SQL `SQL.cs:36-50`、24h 清理 `Database.cs:16-23` 未接线）+ ExDB 重连线程 `Thread.Sleep(10s)` 递归（`IOCP.cs:104-113`） | 等价替代 |
| 网络底座 | `TcpListener` + `AcceptTcpClientAsync` 循环（`ChatServerHost.cs:134-137,183-227`），Socket 异步 IO | `TcpListener` 派生 + `ThreadPool.QueueUserWorkItem` 死循环 accept（`Utilities/Network/IOCPListener.cs:65-95`）；类名 IOCP 但**无完成端口/SocketAsyncEventArgs** | 等价替代 |
| 会话标识 | 0..9999 槽 + 释放后 10s 隔离复用（`ChatServerHost.cs:17-24,300-344`） | socket handle 直接作 index（`Utilities/Network/IOCPConnection.cs:10-16`） | 等价替代 |
| 配置装载 | `ChatServerOptions.Load` + `IniDocument`（159 行自研，BOM/UTF-16、GetPrivateProfileIntA 前缀语义）`ChatServerOptions.cs:62-144`、`IniDocument.cs:9-155` | `Configs.Read` 经第三方 IniParser 库（18 cs/160 函数）读 `config.ini` 12 键（`ChatServer/Configs.cs:38-60`） | 等价替代 |
| 日志 | `ServerLog`（LOG/MESSAGE_LOG/PACKET_LOG 按日文件）+ `MessageLog`（`ServerLog.cs:27-49`、`MessageLog.cs:15-30`） | `Logger`（队列 + 1s 批量刷 RichTextBox + `Data\Logs\Trash\日期.log` + Errors/Warnings 分流）+ `Dumper`（`Logger.cs:11-165`、`Dumper.cs:10-45`） | 等价替代 |
| 授权宿主 | 无（两个 license ini 键只读取上报，`ChatServerOptions.cs:45-49`） | Authenticator（同进程授权客户端，AES-CBC 固定钥）+ WinlicenseSDK 112 条 P/Invoke + `Form_NoLicenseFound`（`Authenticator/Main.cs:12-49`、`WinlicenseSDK.cs`、`ChatServer/Form_NoLicenseFound.cs:13-69`） | 主侧无此面（商业件） |
| GUI | 无 | `Form_Main`（房间树/踢人/封禁/销毁房）、`Form_ChatConversation`（查看器+管理员发言）、`Form_NoLicenseFound` | 主侧无此面（商业件） |
| SQL | 无 | `System.Data.SqlClient` 直连 MuOnline 三表 + 300ms 队列定时器（`ChatServer/SQL.cs:14-51`） | 主侧无此面 |

## 三、功能面对照

### 3.1 客户端登录（head 0x00，房号+票据）——`等价替代（对手侧残缺）`
- 帧布局双侧同构：IGCN 结构 `PMSG_CHAT_CLIENTLOGIN`（h(3B)+btResult@3+RoomNumber@4(2B)+szTicketNumber@6(10B)，`ChatServer/Packets.cs:188-198`）；主侧 `ChatProtocol.IsAuthenticationFrame/TryReadAuthentication`（`ChatProtocol.cs:209-242`：C1/C2 平头 ≥16B、room@4、10B 票据@6 经 XOR3 后 atoi）。
- IGCN `ClientLogin` 方法体反编译失败（`ChatServer/ChatServerProtocol.cs:125-143`），票据校验/进房分支只剩架构总览 §6 的原设计描述；主侧 `AuthenticateClientAsync`（`ChatServerHost.cs:1108-1197`）完整：重复认证拒绝、raw 票据先打日志再 atoi（原生 0x14000AC20 口径）、失败三档日志、成功后成员表+加入通知。判定按结构等价落格，分支核对以残缺为限。

### 3.2 进房与成员表——`主侧独有`（IGCN 侧仅定义未用）
- 主侧有实链：加入通知 `BuildMemberUpdate` C1 0x01（`ChatProtocol.cs:350-360`）、成员列表 `BuildMemberList` C2 0x02 8+11N（`ChatProtocol.cs:362-381`），由 `AuthenticateClientAsync`（`ChatServerHost.cs:1192-1196`）下发。
- IGCN 侧 `CHAT_ADDPARTICIPANT`(0x01) 与 `PMSG_CHAT_CLIENTLIST_COUNT/CHAT_CLIENTLIST`（`ChatServer/Packets.cs:200-245`）**定义后全仓无调用点**（grep 复核），发送侧缺失。

### 3.3 房间聊天（head 0x04）——`一致`
- IGCN `RoomChatMessage`（`ChatServer/ChatServerProtocol.cs:76-123`）：取发送者 `DisplayIndex`、按 `MessageLength` 拷贝正文、`BuxConvert` 解出明文做违禁词检查与日志、**广播原始密文字节**（`GET_CHAT_MESSAGE_PACKET(Message, senderInfo.DisplayIndex)`，`Packets.cs:24-34`：C1 size 04 index len text）；服务端提示走 `RoomChatMessage(int,string)` 加密后向房间成员逐个发送（`ChatServerProtocol.cs:58-74`，`GetMembers().ForEach` 逐发同一密文帧；校验报告 §二 已核）。
- 主侧 `BroadcastChatAsync`（`ChatServerHost.cs:1199-1279`）+ `ForwardChatMessage`（`ChatProtocol.cs:304-331`）：只把 [3] 换成发送者位、原样转发整帧（含 C2/C4 头族、长度 clamp <4B 丢帧不断连，均为 S21 原生口径）+ `MESSAGE_LOG` 四行落盘（`MessageLog.cs:32-78`）。转发语义与回帧内容一致；A2 重邀为主侧 S21 原生自有面（见 3.9）。

### 3.4 保活与空闲回收（head 0x05）——`等价替代`
- IGCN 0x05 空占位直接 return（`ChatServer/ChatServerProtocol.cs:23-24`）；空闲回收 = 10s 定时器扫 `LastActive` 30s 无更新即断（`Utilities/Network/IOCPManager.cs:36-48`，任意收包刷新 `IOCPConnection.cs:70-86`）。
- 主侧 0x05 = 已认证会话保活刷新（`ChatServerHost.cs:1068-1090`），1s 泵回收 30s 无保活的**已认证**会话（`ChatServerHost.cs:824-846`）。同为"30s 空闲清理"职责；触发源与覆盖面差异见差异账 CHAT-D06。

### 3.5 离房/断线/整房解散——`差异(新-CHAT-D03)`
- IGCN：客户端 0x01 = `ClientDisconnect`（`ChatServer/ChatServerProtocol.cs:29-56`）——移除成员、断 socket、广播 `[ -- 名字 has left -- ]`、剩 1 人递归断开实现整房解散；`ChatRoom.Kick` 在 `MemberCount==2` 时整房关闭（`ChatServer/Models/ChatRoom.cs:157-172`）；`MemberCount==0` 即拆房（`ChatRoom.cs:128-141`）。
- 主侧：`HandleDeparture`（`ChatServerHost.cs:1281-1306`）静默退房（原生 leave 广播为 dead call，注释注明），不递归解散，拆房交 10s 空房清扫；0x01/0x02 客户端帧静默吞掉（`ChatServerHost.cs:1060-1064`）。处置见差异账。

### 3.6 上游注册自报帧——`等价替代`
- IGCN：`CSEXIdentificationSend` 发 `SDHP_SERVERINFO`（C1 head 0x00、Type=2、Port、`"IGC.ChatServer"`50B、ServerCode/VIP/MaxHWIDUseCount/ServerType 字段留空）（`ChatServer/ExDBProtocol.cs:101-110`、`ChatServer/Packets.cs:95-118`）；连接结果 `SDHP_RESULT Result==1 → ExDBConnectionDone`（`ExDBProtocol.cs:31-39`）。
- 主侧：`BuildRegistration`（`ChatProtocol.cs:20-31`）C1 0x3A、[3]=regId、端口 2B、"ChatServer"50B、ServerCode=0xFFFD；0x00 ack 记日志（`ChatServerHost.cs:1006-1010`）。同语义（自报端口+名字+登记），码族/尾字段差按口径不算差异。
- 连接方向核实：**双侧 ChatServer 侧行为同向——都是主动外连上游**（IGCN `IOCP.ExDBIOCP.Connect`，`ChatServer/IOCP.cs:45-54`；主侧 `UpstreamConnection.RunAsync→ConnectAsync`，`UpstreamConnection.cs:62-89`）。四小服 §四 铁律 2 所述"EXDS→ChatServer 主动"与本仓主侧代码不符——EXDS/ExDB 侧为纯 listener，应作废撤销（裁定见 §六·五 与《校验与抽查报告》§三）。

### 3.7 开房 0xA0——`一致`
- IGCN `excsChatRoomCreateReqeustRecv`（`ChatServer/ExDBProtocol.cs:66-99`）：建房 → `GenerateTicket(creator,true)` → 回 `FCHP_CHATROOM_CREATE_RESULT`（Type=0 带 Ticket）→ `GenerateTicket(friend,false)` → 改写同帧回第二帧（Type=1），双应答无条件连发。
- 主侧 `TryParseRoomCreation`（`ChatProtocol.cs:33-51`，name@3/friend@13/type@23/双组 id@24-31）→ `CreateRoomForUpstream`（`ChatRoomRegistry.cs:212-276`，空名/满表/回滚分支对齐原生 B980 日志族）→ `BuildAuthenticationResponse` ×2（`ChatProtocol.cs:126-157`，44B：result/room/name/friend/ playerId/serverId/token@32/预留@36/type@40）无条件双发（`ChatServerHost.cs:893-914`）。字段序与语义同构（票据回填一致），帧长/码值差不判差。

### 3.8 邀请 0xA1——`差异(新-CHAT-D01)`
- IGCN `excsChatRoomInvitationRequestRecv`（`ChatServer/ExDBProtocol.cs:41-64`）：房不存在回 `Result=0` 失败帧；成功回 Type=2+Ticket。
- 主侧（`ChatServerHost.cs:916-997`）：房越界/不存在/已连接/无票均**只记日志不发帧**（S21 原生 BCB0 分支口径），成功回 `BuildAuthenticationResponse(type=请求 Type 字节)`。成功路径一致，失败分支差异见差异账。

### 3.9 A2 重邀与 0x50 IP 授权（上游消费）——`主侧独有`
- 主侧：0x04 聊天触发离线成员重邀（`TryCreateReinvite`，`ChatRoomRegistry.cs:325-399`：槽 1 优先、一次性 state=2、1..150B 待投）→ `BuildRoomReinvitation` C1 0x78 A2（`ChatProtocol.cs:159-171`）；0x50 授权入白名单（`TryParseIpAuthorization` C1/C2 双形态，`ChatProtocol.cs:77-111`；`HandleUpstreamPacketAsync` `ChatServerHost.cs:872-885`）。
- IGCN 全仓无 0xA2/0x50 消费面（`ExDBProtocol.Core` 只认 0/160/161，`ExDBProtocol.cs:10-29`）。

### 3.10 断线重连与上游发送队列——`等价替代`（队列为主侧独有）
- 重连：IGCN 断链后 `Thread.Sleep(10s)` 递归重连（`ChatServer/IOCP.cs:104-113`），主动 Disconnect 置 `_isReconnect=false` 不再重连（`ChatServer/IOCP.cs:56-65`）；主侧 while 循环 + 10s `Task.Delay`（`UpstreamConnection.cs:148-156`），`DisposeAsync` 停泵（`UpstreamConnection.cs:327-370`）。策略同构。
- 发送：IGCN `Socket.Send` 同步直发（`Utilities/Network/IOCPManager.cs:213-228`）；主侧 0x80000 有界待发队列 + 单写泵 + 半写续传 + 溢出分型断链（`UpstreamConnection.cs:159-202,372-530`）。队列/背压面为主侧加固独有。

### 3.11 票据体系——`等价替代`
- IGCN：`ChatTicket.ID = Random.Next(0,int.MaxValue)`（`ChatServer/Models/ChatTicket.cs:7-22`），`Tickets.TryRemove` 一次性消费（`ChatRoom.cs:78-86`），**无有效期**，票据挂在房间字典上。
- 主侧：`RegisterUnsafe` 生成 `(rand(1000,2000)<<16)+authSlot`（`ChatRoomRegistry.cs:715-720`），30s 过期 + 10s 清扫泵回收 + `_activeGrants/_consumedGrants` 防重放（`ChatRoomRegistry.cs:76-85,409-525`），全局 5000 票槽。一次性消费语义一致；有效期/表归属为代际差异（主侧 = S21 原生口径），见 CHAT-D04。

### 3.12 房间管理与容量——`等价替代`
- IGCN：房号池 `PoolManager(1000)`（`ChatManager.cs:104`、`ChatServer/PoolManager.cs:9-46`）、显示位池 15（`ChatRoom.cs:182`）、**无成员上限**、10s 清扫 `MemberCount<2 且房龄>30s`（`ChatManager.cs:21-27`，即 ≤1 人旧房即关、≥2 人房不清扫；初版"有人房永不清扫"表述与引文矛盾，已按校验报告更正）。
- 主侧：5000 房 / 每房 10 人 / 5000 票槽（`ChatRoomRegistry.cs:63-65`）、10s 清扫 `空房 且 LastActivity 超时`（`ChatRoomRegistry.cs:644-659`；A2 刷新基准为底册 §5.3 已接受差异，判 `差异(已登记-底册§5.3)` 的注记项）。容量/清扫口径差异见 CHAT-D04。

### 3.13 IP/接入控制——`差异(新-CHAT-D02)`
- IGCN：accept 回调查 SQL 黑名单 `IGC_FriendChat_BannedIPs`（`ChatServer/IOCP.cs:137-151` + `ChatServer/Database.cs:46-64`，IPv6 前缀剥离），GUI 手工封禁写库（`Form_Main.cs:280-355`）；无白名单/授权概念。
- 主侧：`ControlIPActive` 精确 =1 门 + 0x50 授权白名单 + 未授权默认拒（`ChatServerHost.cs:390-436`、`IpAccessManager.cs:42-147`），MaxIpConnection 为默认关闭的可选加固（`ChatServerOptions.cs:22-23,130`）。模型方向相反（拒接制 vs 许可制），主侧 = S21 原生。

### 3.14 违禁词过滤——`主侧无此面`
- IGCN：`ProhibitedWords.Read` 读 `Data\IGC_ProhibitedWords.xml`（缺文件回退 `..\IGCData\` 后静默跳过，`ChatServer/ProhibitedWords.cs:12-39`），聊天按空格切词首个命中即拒绝广播、只回发送者 `Content filtered` 提示（`ChatServer/ChatServerProtocol.cs:99-117`）。
- 主侧无任何词过滤（原生聊天路径 `sub_14000A660` 无此环节，主侧底册同口径）。

### 3.15 SQL 直连与聊天记录——`主侧无此面`
- IGCN：三表 `IGC_FriendChat_MessageLog / BannedIPs / BannedCharacters`；`SQL.EnqueueQuery` 300ms 队列批量执行（`ChatServer/SQL.cs:36-51,106-109`）、`'?'→@n` 参数化（`SQL.cs:53-81,116-152`）、按天清理定时器（未接线，`Database.cs:9-33`）、历史查询 `TOP {0}` string.Format（`Database.cs:35-44`，无调用点）。
- 主侧：聊天记录落 `MESSAGE_LOG\yyyy-MM-dd.txt` 四行块（`MessageLog.cs:32-78`），无数据库依赖（S21 原生即文件日志）。

### 3.16 配置体系——`等价替代`
- 键语义对照：IGCN `[Network] Port=55980/ExDB_Port=55906/ExDB_IP`、`[Database] Name/Address/Port/User/Password`、`[General] ChatHistorySendCount/MessageLogCleanerSaveLastDays/LogMessagesToDatabase/LanguageFileName/LanguageCodepage`（`ChatServer/Configs.cs:47-59`）。
- 主侧 `[ChatServerInfo]` 18 键：原生业务 8 键（DataServer*/JoinServer*/ChatServerPortTCP/ChatServerPort/MaxPacketPerSecond/ControlIPActive，`ChatServerOptions.cs:9-13`）+ license 观测 2 键 + 扩展 8 键；缺键告警、越界即用不加 clamp（`ChatServerOptions.cs:67-95`）。键集差异属产品线/代际，读取语义（int 前缀解析、非数字读 0）为等价替代（`IniDocument.cs:115-155`）。

### 3.17 国际化——`主侧无此面`
- IGCN `Language.Read` 10 条系统文案可由 `Data\Languages\<file>` 覆盖 + `LanguageCodepage` 控制消息/日志/DB 编码（`ChatServer/Language.cs:11-49`、`Configs.cs:58-59`）；主侧定死 Latin1（`ChatProtocol.cs:18`、`ServerLog.cs:31-33`），无语言文件（S21 原生无此面）。编码差记入 CHAT-D05。

### 3.18 日志——`等价替代`
- IGCN `Logger`：内存队列 + 1s 批量上屏/落 `Data\Logs\Trash\日期.log`，非 Normal 另写 `Errors.log/Warnings.log`（`Logger.cs:113-165`）；主侧 `ServerLog`：LOG\ 按日（原生格式 HH:mm:ss + Latin1 字节）/可选 PACKET_LOG\，MESSAGE_LOG 独立（`ServerLog.cs:27-49,81-135`）。同职责不同介质；主侧附加 Latin1 违例计数器（`ServerLog.cs:62-64,139-150`）。

### 3.19 崩溃兜底——`等价替代`
- IGCN `Dumper`：AppDomain/TaskScheduler/Application.ThreadException 三钩子 → XOR 混淆追加 `CrashLog.log`（`Dumper.cs:10-81`）；主侧同三钩子中的 AppDomain 钩子 + 原生 `SetUnhandledExceptionFilter` + `MiniDumpWriteDump(0x10|0x40)` 一次性写 dmp（`CrashDump.cs:13-119`）。同为"异常不静默"职责，产物形态不同。

### 3.20 授权宿主（Authenticator/Winlicense）——`主侧无此面`
- IGCN：`Authenticator.Main.Initiate`（无调用点）→ WLRegGetStatus 门槛 → auth1/auth2.igcn.mu:34338/34339 轮转 4 次 → 2 字节挑战 ×70 握手 → AES-CBC（固定 key/IV）sSystemInfo(WLHardwareGetID)（`Authenticator/Main.cs:12-49`、`Authenticator/Network/Client.cs:22-61`、`Protocol.cs:52-130`、`Cipher.cs:25-49`、`Packet.cs:17-50`、`Authenticator/Network/PacketManager.cs:9-58` 8192 上限）；`ToolsAuthServer/Models/ErrorCodes.cs` 错误码表。**整链在盘上副本未接线，且属 IGCN 商业件特征，定性注明，不进缺口分母。**

### 3.21 GUI 管理面——`主侧无此面`
- IGCN：房间树实时增删（`Form_Main.cs:94-164`）、查看器（`Form_ChatConversation.cs:12-75`）、销毁房/导出聊天/踢人/封角色/封 IP（`Form_Main.cs:197-355`，封禁写 SQL 后全连接扫描踢线 `IOCP.ChatServer.FindAll`，`IOCP.cs:193-201`）；主侧运维面走 status.json + ip-control.request 文件通道（`ChatServerHost.cs:1387-1492`、`Program.cs:168-191`），无 GUI。

### 3.22 自检/对拍件——`主侧独有`
- 主侧 `SelfTest`（`SelfTest.cs:7-65` DES/DESX 已知向量）、`IntegrationSelfTest`（`IntegrationSelfTest.cs:11-37` 端到端台架）、`GapRegressionSelfTest`（`GapRegressionSelfTest.cs:13-64` 63 项回归）、`OriginalCompatibilityProbe`（`OriginalCompatibilityProbe.cs:26-292` 原版 A/B 对拍：充当 EXDS/JS 假上游收原版注册帧、8 种票据线格式探测）、`PacketInspector`（capture-only 取证，`PacketInspector.cs:7-64`）。IGCN 无对应物（Dumper 只覆盖崩溃面，见 3.19）。

### 3.23 内存池——`等价替代`
- IGCN `PoolManager` 房号池(1000)/显示位池(15)（`ChatServer/PoolManager.cs:9-46`）；主侧无池对象，房号/票据槽/会话槽用线性扫描 + 隔离窗口实现同职责（`ChatRoomRegistry.cs:661-674,710-713`、`ChatServerHost.cs:300-336`）。

### 3.24 限流与加固——`主侧独有`
- pps 限流（`ChatServerHost.cs:1343-1367`，increment-then-compare 对齐原生 14870）、每连接 0x40000 发送队列 + Type 1/2/4 溢出分型（`ClientSession.cs:10-135`）、2048B 分派门（`ChatServerHost.cs:634-640`）、接收 headroom 封顶（`ChatServerHost.cs:566-594`）。IGCN 均无。

## 四、逐函数台账

### 4.1 主侧 23 文件逐文件

| # | 主侧文件（行/成员） | 对手侧对应（IGCN 相对根） | 判定 |
|---|---|---|---|
| 1 | `ChatDesx.cs`（258/11）DES-ECB + W1/W2 白化（16-71）、C1/C2↔C3/C4 包裹与 0xFF 内尺寸占位（78-144,104-118）、TryUnwrap（151-227） | 无 DESX 面；对手混淆仅 `ChatServer/Crypt.cs:7-28` BuxConvert{FC,CF,AB} 与 `:30-73` DecXor32 32B 表 | **主侧独有**（S21 原生 C3/C4 加密层；对方仅两层明码混淆） |
| 2 | `ChatPacketStreamDecoder.cs`（227/15）C1..C4 拆帧（146-226）、最小 3 门与 [1]/[2] 尺寸错（186-205）、积压溢出记录（92-111） | `ChatServer/PacketManager.cs:23-74` Process（同 C1/C3 1B、C2/C4 2B 大端长度；不校验 size，size=0 递归风险） | **等价替代** |
| 3 | `ChatProtocol.cs`（465/26） | Xor3/Xor32 同钥表：`ChatServer/Crypt.cs:7-73` → `一致`；A0/A1 解析与 44B 回帧、注册帧、0x78 A2、0x50：`ChatServer/ExDBProtocol.cs:41-99,101-110` + `ChatServer/Packets.cs:85-198` → 0xA0/0xA1/自报 `一致`（3.6-3.8），A2/0x50 `主侧独有`；聊天帧读转发（262-331）→ `ChatServer/ChatServerProtocol.cs:76-123` `一致`；成员帧（350-381）→ 对手 `Packets.cs:200-245` 仅定义未用 `主侧独有` | **一致 / 主侧独有**（分族如左） |
| 4 | `ChatRoomRegistry.cs`（779/39）房/票/成员表 | `ChatServer/ChatManager.cs:11-109`（建房/查房/拆房/清扫）+ `ChatServer/Models/ChatRoom.cs:19-199`（票/成员/日志/Kick）+ `Models/ChatTicket.cs:7-22` + `Models/ChatMember.cs:5-19` + `ChatServer/PoolManager.cs:9-46` | **等价替代**（核心同构）；一次性/过期/5000 槽/A2 一次性重邀细节 `主侧独有`（S21 原生）；Kick 整房关闭与递归解散 `对方独有`（3.5, CHAT-D03）；清扫/票寿命口径 `差异(新-CHAT-D04)` |
| 5 | `ChatServerHost.cs`（1788/35）监听/接受/分派/双泵/上游分派/status | `ChatServer/IOCP.cs:122-206` ChatServerIOCP（accept 门禁/收包腿/断开）、`:43-120` ExDBIOCP、`ChatServer/ChatServerProtocol.cs:10-27` 分派、`Utilities/Network/IOCPManager.cs:84-228` 阻塞收与 Send、`Form_Main.cs:197-355` 管理动作 | **等价替代**（0x00/04/05 分派与未知头保连 `一致`，1060-1104 vs ChatServerProtocol.cs:12-27）；0x01 客户端离开语义 `差异(新-CHAT-D03)`；status.json/ip-control/双泵自愈 `主侧独有`；SQL 黑名单门 `差异(新-CHAT-D02)` |
| 6 | `ChatServerOptions.cs`（145/24） | `ChatServer/Configs.cs:10-62`（12 键） | **等价替代**（键集产品线差异；license 2 键仅观测 `主侧独有` 注记） |
| 7 | `ClientSession.cs`（247/26）会话壳/发送队列/溢出 | `Utilities/Network/IOCPConnection.cs:8-94` + `Utilities/Network/IOCPManager.cs:213-228` Send | **等价替代**（会话壳）；0x40000 队列与 Type 1/2/4 `主侧独有` |
| 8 | `CrashDump.cs`（142/7） | `Dumper.cs:8-85` | **等价替代** |
| 9 | `GapRegressionSelfTest.cs`（2145/73） | 无 | **主侧独有**（台架） |
| 10 | `IniDocument.cs`（159/8） | `IniParser/` 18 cs（`Parser/IniDataParser.cs:44-108` 等，160 函数） | **等价替代**（自研轻量解析 vs 第三方库；BOM/UTF-16 支持为 `主侧独有` 注记） |
| 11 | `IntegrationSelfTest.cs`（1540/31） | 无 | **主侧独有**（台架） |
| 12 | `IpAccessManager.cs`（148/10） | 最近似 `ChatServer/Database.cs:46-64` IPBanned + `ChatServer/IOCP.cs:136-151` 拒接；白名单概念无 | **差异(新-CHAT-D02)** |
| 13 | `MessageLog.cs`（151/6） | `ChatServer/Models/ChatRoom.cs:88-116` LogMessage（内存 List + 可选 SQL 入队） | **等价替代**（介质：文件 vs 内存+SQL；容量无上限缺陷两侧注记） |
| 14 | `OriginalCompatibilityProbe.cs`（1174/69） | 无 | **主侧独有**（对拍件） |
| 15 | `PacketInspector.cs`（65/3） | 无 | **主侧独有**（capture-only 取证） |
| 16 | `Program.cs`（243/8） | `ChatServer/Program.cs:13-25` + 装配 `ChatServer/Form_Main.cs:14-29` | **等价替代**（装配）；--self-test/--integration-test/--probe-original/--run-for-ms/--port/stop.request `主侧独有` |
| 17 | `SelfTest.cs`（317/11） | 无 | **主侧独有**（台架） |
| 18 | `ServerLog.cs`（229/13） | `Logger.cs:10-199` | **等价替代** |
| 19 | `SessionCloseException.cs`（4/0） | 无对应类型 | **主侧独有**（类型辅助） |
| 20 | `UpstreamConnection.cs`（534/17） | `ChatServer/IOCP.cs:43-120` ExDBIOCP（Connect/Send/reconnect） | **等价替代**（单上游 vs 双上游 `主侧独有`；0x80000 队列 `主侧独有`；重连策略 `一致`） |
| 21 | `MuServer.ChatServer.csproj`（15） | `IGC.ChatServer.csproj`（.NET 4.8 WinForms） | **等价替代** |
| 22 | `ChatServer.ini`（52，18 键） | `config.ini`（不在盘；键语义经 `ChatServer/Configs.cs:38-60` 还原） | **等价替代** |
| 23 | `ChatServer.ini.template`（52） | 无 | **主侧独有**（模板件；18 键与代码面平账见 GapRegressionSelfTest.cs:1994） |

### 4.2 对手侧按项目/类归并（512 函数去向）

| IGCN 模块（函数数） | 主侧去向 | 判定 |
|---|---|---|
| ChatServer/01 主程序与主窗体（25：Program、Form_Main 及 Designer） | Program.cs、ChatServerHost.cs | 装配 `等价替代`；GUI/踢/封/销毁/导出 `主侧无此面` |
| ChatServer/02 聊天房间与成员（27：ChatManager、ChatRoom、ChatMember、ChatTicket、PoolManager） | ChatRoomRegistry.cs | `等价替代`（房/票/成员）；A2/一次性/容量 `主侧独有`；Kick 递归解散 `对方独有` |
| ChatServer/03 协议封包与分发（29：ChatServerProtocol、ExDBProtocol、Packets、PacketManager、Crypt、Extensions） | ChatProtocol.cs、ChatPacketStreamDecoder.cs、ChatDesx.cs、ChatServerHost.cs | 码族/回帧 `一致`（3.3/3.6/3.7）；ClientLogin `等价替代（反编译残缺）`；A2/0x50/成员实链 `主侧独有`；DESX 无对应 `主侧独有` |
| ChatServer/04 网络与 IOCP（15：IOCP 及内部类） | ChatServerHost.cs、UpstreamConnection.cs、ClientSession.cs | `等价替代`；注记：`IOCP.Start` 空壳/字段无赋值/收包丢弃属**反编译残缺（未接线）**，非行为判差（IGCN 架构总览 §10 #1/#2） |
| ChatServer/05 数据库与 SQL（16：SQL、Database） | 无 | **主侧无此面**（对方独有；InitLogsClearTimer/Start/GetMessageLogs/CharacterBanned 未接线未用） |
| ChatServer/06 配置语言与内容过滤（32：Configs、Language、ProhibitedWords） | ChatServerOptions.cs、IniDocument.cs | 配置 `等价替代`；国际化/违禁词 `主侧无此面` |
| ChatServer/07 聊天查看器与授权窗体（20：Form_ChatConversation、Form_NoLicenseFound 及 Designer） | 无 | **主侧无此面**（GUI，商业件） |
| ChatServer/08 系统与运行时杂项（5：Kernel32、Properties） | 无对应 | **对方独有**（脚手架） |
| Authenticator/01 授权入口与网络（20：Main、Client、Protocol、PacketManager、Packet、ToolIDs、INoLicenseForm） | 无 | **主侧无此面**（商业件；Initiate 无调用点 = 未接线） |
| Authenticator/02 加密与事件日志（11：Cipher、EventLogManager） | 无 | **主侧无此面**（商业件） |
| Utilities/01 网络与 IOCP 框架（28：IOCPListener、IOCPManager、IOCPConnection） | ChatServerHost.cs/ClientSession.cs 内建实现 | **等价替代**（TcpListener 阻塞模型 vs async） |
| IniParser 01/02/03（160：解析器/模型/读写） | IniDocument.cs | **等价替代**（第三方库 vs 自研 159 行） |
| Common/01 日志与崩溃转储（12：Logger、Dumper、SystemTime） | ServerLog.cs、MessageLog.cs、CrashDump.cs | **等价替代** |
| Common/02 Winlicense 与许可证结构（112：WinlicenseSDK、sLicenseFeatures） | 无 | **主侧无此面**（商业件；实际仅调用 WLRegGetStatus/WLHardwareGetID 两函数，grep 复核 `Authenticator/Main.cs:20`、`Authenticator/Network/Protocol.cs:88`） |
| Common/03 程序集信息（0：AssemblyInfo） | 无对应 | **对方独有**（脚手架） |
| ToolsAuthServer/Models/ErrorCodes.cs（22 行，枚举；归 Common/授权账） | 无 | **主侧无此面**（服务端本体不在盘） |

## 五、差异账（`差异(新)`）

| 建议 ID | 面 | 双侧证据 | 一句话处置建议 |
|---|---|---|---|
| CHAT-D01 | A1 邀请失败分支 | 对 `ChatServer/ExDBProtocol.cs:51-58`（房不存在回 `Result=0` 帧）；主 `S21-ChatServer/src/ChatServerHost.cs:927-958`（越界/无房仅记日志不发帧，原生 BCB0 口径） | 不回迁：失败帧属 IGCN 生态语义，主侧与 S21 原生一致，登记跨代差异备查 |
| CHAT-D02 | 客户端接入控制模型 | 对 `ChatServer/IOCP.cs:136-151` + `ChatServer/Database.cs:46-64`（SQL 黑名单拒接制 + GUI 封禁 `Form_Main.cs:280-355`）；主 `ChatServerHost.cs:390-436` + `IpAccessManager.cs:42-147`（ControlIPActive 精确=1 门 + 0x50 白名单许可制） | 不回迁：主侧 = S21 原生门语义；IGCN 黑名单只作运营特性参考 |
| CHAT-D03 | 离房通知与整房解散链 | 对 `ChatServer/ChatServerProtocol.cs:29-56`（0x01 客户端主动离开：广播 has-left + 剩 1 人递归断开）+ `ChatRoom.cs:157-172`（Kick MemberCount==2 整房关闭）；主 `ChatServerHost.cs:1060-1064`（0x01/0x02 静默）+ `:1281-1306`（断线静默退房，原生 leave 广播 dead call） | 保留主侧（S21 原生形状）；需要运营提示时走 MESSAGE_LOG/管理面，不复制递归解散 |
| CHAT-D04 | 房间清扫与票据寿命口径 | 对 `ChatManager.cs:21-27`（MemberCount<2 且房龄>30s，有人房永不清）+ `ChatRoom.cs:78-86`（票无过期）；主 `ChatRoomRegistry.cs:621-659`（空房+LastActivity+10s）+ `:715-733`（票 30s 过期、5000 槽）；A2 刷新基准已属主侧底册 §5.3 已接受差异（判 `差异(已登记-底册§5.3)` 注记） | 保留主侧（S21 原生参数与清扫基准）；IGCN 口径不回迁 |
| CHAT-D05 | 聊天/日志编码 | 对 `ChatServer/Configs.cs:58-59`（LanguageCodepage 默认 65001 作用消息/语言/DB）+ `ChatServerProtocol.cs:65-66,92`；主 `ChatProtocol.cs:18` + `ServerLog.cs:31-33`（Latin1 定死） | 不回迁：S21 原生无 codepage 键；中文样本缺口见底册 L-19 |
| CHAT-D06 | 空闲回收覆盖面 | 对 `Utilities/Network/IOCPManager.cs:36-48`（10s 泵断 30s 无收包的**全部**连接）；主 `ChatServerHost.cs:824-846`（仅**已认证**会话按 0x05 保活回收，未认证会话不受 30s 回收） | 保留主侧（原生 0x1400067C0 口径）；未认证连接由尺寸/pps 门与逐出策略兜底 |

- 全部 6 条 `差异(新)` 的处置方向均为"保留主侧"——本轮**未发现主侧相对 IGCN 的功能缺口**；IGCN 侧多出的面（SQL/GUI/违禁词/国际化/授权）与 S21 原生无关，判 `主侧无此面`/`对方独有`，不进缺口分母。

## 六、结论

### 6.1 双侧一致/等价定案（核心链）
1. **客户端协议族同构**：登录=房号+10B 票据（布局同构，IGCN 侧方法体反编译残缺）、发言 0x04 原样转发仅换发送者位、未知头记日志保连、0x05 占位/保活 + 30s 空闲回收职责等价（§3.1/3.3/3.4）。
2. **上游 0xA0/0xA1 逐字段同构**：开房双应答（Type=0/1 各带票据）与邀请应答（Type=2 带票据）字段序一致（Result/Room/Name/Friend/Number/ServerId/Token/Trash/Type），票据回填一致；失败分支差异见 CHAT-D01（§3.7/3.8）。
3. **混淆层同钥同算法**：BuxConvert{FC,CF,AB} ≡ 主侧 Xor3（`ChatProtocol.cs:10` vs `ChatServer/Crypt.cs:75-80`）；DecXor32 32 字节表逐字节同钥同向推进（`ChatProtocol.cs:11-17,407-414` vs `ChatServer/Crypt.cs:30-73`）——纯码值面判 `一致`。
4. **连接方向同向**：两侧 ChatServer 均为主动外连上游 + 断链 10s 重连（§3.6/3.10）；注册帧同族同语义（双方均 C1 sub=00 自报"端口+名字"；Type=2 vs regId 与帧长属码值/布局差异，按口径不判差——初版"帧族不同"系把 size 字节 0x3A 误当族标记，已按校验报告更正）。
5. **拆包/配置/日志/崩溃兜底四底座等价替代**：C1..C4 头族拆帧、INI 读取（含非数字读 0 语义）、按日文件日志、三钩子异常兜底（§二、3.16/3.18/3.19）。

### 6.2 对方独有（代际演进 / IGCN 商业件，均不进缺口分母）
| 面 | 证据 | 定性 |
|---|---|---|
| WinForms GUI（房间树/查看器/踢/封/销毁/导出/退出确认） | `Form_Main.cs:63-361`、`Form_ChatConversation.cs:12-75` | 商业件 |
| SQL 直连三表 + 300ms 队列 + 日清理（清理未接线） | `SQL.cs:14-51`、`Database.cs:9-44` | 商业件 |
| 授权链（Authenticator + Winlicense + NoLicense 窗体；在盘副本未接线） | `Authenticator/Main.cs:12-49`、`WinlicenseSDK.cs:1-479` | 商业件（未接线） |
| 违禁词过滤（XML 加载 + 命中拒发回提示） | `ProhibitedWords.cs:12-44`、`ChatServerProtocol.cs:99-117` | 产品线差异 |
| 国际化（10 文案 + LanguageCodepage） | `Language.cs:11-49` | 产品线差异 |
| 服务端提示帧族（"[ -- ... -- ]" 系统消息加密后逐成员发送） | `ChatServerProtocol.cs:58-74`、`Form_Main.cs:211,269-276,303-310` | 产品线差异 |
| Logger Errors/Warnings 分流 + Trash 目录；Dumper XOR 混淆 CrashLog | `Logger.cs:113-165`、`Dumper.cs:47-81` | 产品线差异 |

### 6.3 主侧独有（S21 原生自有 / 对拍件 / 加固，非缺口）
| 面 | 证据 |
|---|---|
| DESX C3/C4 加密层（密钥/白化/0xFF 占位） | `ChatDesx.cs:13-227` |
| A2 重邀 + 1..150B 待投消息 + 一次性票槽 | `ChatRoomRegistry.cs:325-399`、`ChatProtocol.cs:159-171` |
| 0x50 IP 授权白名单 + ControlIPActive 精确=1 门 + ip-control.request 文件通道 | `ChatProtocol.cs:77-124`、`ChatServerHost.cs:1387-1492` |
| 成员列表 C2 0x02 与加入通知 C1 0x01 实链 | `ChatProtocol.cs:350-381`（IGCN 仅定义未用 `Packets.cs:200-245`） |
| 双上游（EXDS+JS）+ 0x80000 有界待发队列/单写泵/半写续传；每连接 0x40000 队列 + Type1/2/4 | `UpstreamConnection.cs:694-723,372-530`、`ClientSession.cs:95-135` |
| pps 限流、2048B 分派门、接收 headroom、0..9999 槽 + 10s 隔离、端口 WORD 截断 | `ChatServerHost.cs:634-640,1339-1367,300-344,730-746` |
| status.json 运维投影、stop.request、--port/--run-for-ms、三自检台架 + OriginalCompatibilityProbe + PacketInspector | `ChatServerHost.cs:1502-1758`、`Program.cs:24-42,168-191` |
| ini 模板/缺键告警/GetPrivateProfileIntA 前缀语义/license 键观测 | `ChatServerOptions.cs:62-144`、`IniDocument.cs:51-155` |

### 6.4 主侧无此面（对手侧有、主侧确认不存在且与 S21 原生一致）
SQL 直连与黑名单封禁、GUI 管理面、违禁词过滤、国际化语言包、授权宿主（Authenticator/Winlicense）、服务端提示帧族——均见 §3.14-3.21 与 §6.2，属商业件/产品线差异。

### 6.5 对既有登记的核订反馈（本轮未动任何底册）
1. **方向登记撤销（裁定）**：四方源码 + 原生伪码（EXDS 侧全 shard 仅 WSAAccept 无 connect）+活体探针一致证实——四季 ChatServer 全部**主动外连**上游 + 断链 10s 重连，EXDS/ExDB 为纯 listener（主侧 `UpstreamConnection.cs:62-89` ConnectAsync，对齐原生 sub_140009AB0 connect 循环与 OriginalCompatibilityProbe 的"假上游收原版注册"取证形状 `OriginalCompatibilityProbe.cs:49-93`）。《四小服》§四 铁律 2 "MUDevs/白熊原生线是 EXDS 主动连 ChatServer" **应作废撤销**；本册初版"进程侧入站腿"的回护说法无据，收回——以《校验与抽查报告》§三 裁决为准（裁册B"撤销"定性）。注册帧同族同语义（见 §六·四），非真差异。
2. 四小服 §3.1 的 IGCN 定性（反编译残缺清单、主动连 ExDB、SQL 三表、0x00/01/04/05 族、0xA0/A1、C1 00 自报）本轮全部源码复核成立，无证伪项。
3. 主侧底册（`S21-ChatServer/docs/ChatServer_现状总账_2026-09-17.md`）§5.3 已接受差异（A2 刷新基准）与 §2.1 现值在 IGCN 对照下无冲突；CHAT-D01..D06 为新增跨代差异登记建议，处置均为"保留主侧"。
