# ConnectServer 多季对比:S21 重写 vs MuEmu-CS(C# 参照系)

> ★ **2026-11-04 迁移注记**:本件由 _函数对照表/connect/ConnectServer-多季对比/ 或 _功能面对照/connect/cs-multiseason/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> 日期:2026-11-03。执行者:MU 服务端多季对比子 agent(ZCode)。
> 一句话结论:MuEmu-CS(CSEmu,svn-muemu 社区系,netcoreapp3.1)与本仓 S21 重写是**同语言、无继承关系**的两条实现线——主侧每个面都锚定 S21 原生伪码复刻,MuEmu 特有面(GS 反拨注册+apiKey 令牌、好友系统中继、Gens 排名 DB 后台、Chat 第二监听、纯动态列表)主侧一概没有;两侧在 MU 家族公共协议骨架上重合:欢迎帧 C1 04 00 01 逐字节一致、C2 F4 06 条目同为 4B(u16LE+load+服型)、22B C1 F4 03 同布局、GS 周期上报负载+过期除名同构;**MuEmu 列表第 4 字节填 GS 注册声明的 Type(PVP/NoPVP),构成继 S12 btPlayType、S21 原生 type@53 之后 A-5 的第三条独立谱系互证**;MuEmu 无 JoinServer(登录在 GS)、无 HWID/AntiDDos/UDP 心跳/版本闸/A8/静态列表文件,主侧这些面全部判主侧独有(S21 原生),无新增缺口候选。
>
> 必读文档说明:任务卡原写工作区根,实际该评估在 `E:\IGCN S21\MuEmu-CS参照评估_2026-09-07.md`(总目录核对补正);本次仍以 MuEmu 侧既有注释册(`E:\IGCN S21\参考-MuEmu-CS\_函数对照表\CSEmu\00~05`)作局部对照线索,判定全部回两侧源码核对。

判定词口径:`一致` / `等价替代` / `差异(已登记-<ID>)` / `差异(新)` / `对方独有` / `主侧独有` / `主侧无此面`。只看整体功能与结构(读写数据、校验、分支、回帧语义、状态机形状、配置键语义);码值(head/sub/码号)、常量、跨代帧长一律不算差异。MuEmu 不是某个赛季,其差异定性用**参照系差异**(不进缺口分母,总账 §〇:IGCN/MuEmu 差异化功能只作可选增强);主侧侧差异仍查总账 §三 引用其 ID。

## 一、语料与规模

| 侧 | 根 | 文件数 | 行数 | 函数/成员规模 | 说明 |
|---|---|---|---|---|---|
| 主侧(S21 重写,.NET 8) | `E:\MU单机\S20S21服务端逆向\S21-ConnectServer\src\` | 13 个生产 .cs(+csproj/ini/台架另计) | 4,322 | 台账 **178 行**(生产成员逐条;台架钩子 7 行标注 + 台架文件归并 1 行另附) | AntiDdosGuard / ClientSession / ConnectServerHost(.cs+.JoinLink.cs) / ConnectServerOptions / IniDocument / JoinLinkFrameReader / JoinLinkSendQueue / Program / ServerListEntry / ServerLog / UdpFrameReader / VersionMismatchFrame |
| 对手侧(MuEmu-CS,CSEmu,netcoreapp3.1) | `E:\IGCN S21\参考-MuEmu-CS\CSEmu\` | 20 个 .cs | 1,103 | 有语义成员约 76(按其侧注释册逐属性口径 116/18 模块文件) | Program / ServerManager / ClientManager / XmlManagement / XML\CSConfigDto / Network\(WZConnectServer、CSSession、OPCodes、FilteredMessageHandler、WZChatServer、ChatManager、Services\4、Data\ServerDto、ChatServices\4) |
| MuEmu 网络底座(CSEmu.csproj 直接引用) | `E:\IGCN S21\参考-MuEmu-CS\SimpleModulus\`(WebZen.csproj) | 本次细读 5 个关键文件(全 Network\ 共 8 文件 1,745 行) | 1,596 | WZServer/WZClient/Packet 解码器×2/编码器×2/MessageFactory/SimpleModulus/PacketEncrypt | CSEmu 全部 TCP/分帧/加密都住在这一层,对照时按"S12 的 IOCP.cpp"同地位处理 |

GS 侧佐证(必要时按任务卡越界查证,以 CSEmu 为准):`MuEmu\Network\ConnectServer\CSClient.cs`(GS 拨 CS、CRegistryReq/CKeepAlive 10s、Type 来自 `Program.XMLConfiguration.GamePlay.PVP?0:1`)、`MuEmu\Program.cs:152-153`(仅 GS 装 SimpleModulus 钥匙)、grep 全仓 `JoinServer` **0 命中**。

## 二、结构对比

### 2.1 文件/模块映射

| MuEmu-CS(CSEmu + WebZen 底座) | 主侧(.cs) | 对应关系 |
|---|---|---|
| Program.cs(Main/fillFile/SubSytem) | Program.cs + ConnectServerHost.cs::RunAsync | 进程装配;MuEmu 多 ChatServer 第二监听 + Gens 后台线程,主侧多 UDP/JS 链/运维环;停机=控制台字面量 vs stop.request |
| SimpleModulus\Network\WZServer.cs(TcpListener + AcceptClients + OnRecv + FreeIndex)+ WZClient.cs | ConnectServerHost.cs::AcceptLoopAsync/Admit + ClientSession.cs::RunAsync/WriteAsync | TCP 受理、分帧、派发、出站、关闭 |
| WZPacketDecoderSimple::Decode(Packet.cs:211-327) | ClientSession.cs::ProcessBufferedFramesAsync(+Common 的 MuPacketStreamDecoder) | 分帧与尺寸门;MuEmu C1..C4 全收、未知码 log+drop;主侧 C1/C2 前缀门+白名单+限流(S21 原生) |
| WZPacketEncoder::Encode(Packet.cs:357-437,契约反射组帧) | ClientSession.cs::TryBuildServerListPacket/BuildConnectionInfoPacket + VersionMismatchFrame.cs(手组帧) | 出站组帧;同一线字节族 |
| MessageFactory.cs(注册表)+ OPCodes.cs | ClientSession.cs::IsWhitelisted/HandleFrameAsync switch | 派发表 |
| ServerManager.cs(注册表/心跳/老化/广播)+ ClientManager.cs(好友名单中继) | ConnectServerHost.cs(列表状态)+ —— | 服务器表/心跳老化等价;好友中继 MuEmu 独有 |
| Network\Services\(C2S/S2C 契约 + MainServices 处理器) | ClientSession.cs::HandleFrameAsync 各 Handle/Send | 协议处理器 |
| XmlManagement.cs + XML\CSConfigDto.cs(configuration.xml) | IniDocument.cs + ConnectServerOptions.cs(ConnectServer.ini) | 配置系统(XML 序列化 vs INI 词法) |
| 无列表文件(纯 GS 注册) | ServerListEntry.cs + ConnectServerHost.cs::LoadServerList/WatchServerListAsync | 列表来源:动态注册 vs 静态文件+热重载 |
| 无(无 JS 概念) | ConnectServerHost.JoinLink.cs + JoinLinkSendQueue.cs + JoinLinkFrameReader.cs | CS→JS 链主侧独有 |
| SimpleModulus.cs + PacketEncrypt.cs(Rijndael) | ——(只有 HWID XOR{FD,48,FF}、A8 XOR{FC,CF,AB} 化妆) | 加密存货;见 §三 面 1 与 §五 A6 |
| WZChatServer.cs + ChatManager.cs + ChatServices\ | —— | Chat 骨架/死代码,MuEmu 独有 |
| Serilog(Program.cs:44-51) | ServerLog.cs | 日志 |

### 2.2 线程与 IO 模型

| | MuEmu-CS | 主侧 |
|---|---|---|
| 受理 | `Task.Run(AcceptClients)`:`await _listener.AcceptSocketAsync()` 循环,FreeIndex 1..999 满则 Disconnect(WZServer.cs:72-89,158-169) | `AcceptTcpClientAsync` 循环,异常 200ms 重试;三门序 AntiDDos→MaxIp→10k 槽(ConnectServerHost.cs:414-481,488-574) |
| 收包 | APM:`BeginReceive` 2048B → `async void OnRecv`,一次 recv 进 MemoryStream 解码循环,异常/0 字节即断(WZServer.cs:91-156,235-238) | async/await 每会话读循环,跨 recv 累积 + 5s 半帧期限(ClientSession.cs:98-223) |
| 发包 | `SendAsync(Socket.SendAsync)` 每消息直发,无上限门(WZServer.cs:240-251) | await 写 + 0x800 出站门 + 失败断连审计(ClientSession.cs:743-789) |
| 定时器 | 无独立定时器:GS 心跳是 **GS 侧**线程每 10s 发 KeepAlive(CSClient.cs:67-77);CS 侧老化在取列表时惰性触发(ServerManager.cs:113-132) | `PeriodicTimer` 六环:闲置 30s、心跳 2s、列表 mtime 2s、status 500ms、JS 退避 1..30s、UDP 重绑 5s,全部 Supervise 兜底(ConnectServerHost.cs:303-382) |
| 关闭 | `Disconnect(true)` + OnDisconnect 用 `FirstOrDefault` 摘表(WZServer.cs:65-70,267-277);进程退出 `thread.Abort()`(Program.cs:101) | 幂等 TryDispose + 快照枚举 + 有界等待(ConnectServerHost.cs:1246-1313) |

### 2.3 队列与缓冲

- MuEmu:无发送队列(直发);收缓冲 2048B(WZServer.cs:176),**跨 recv 残帧丢失**——解码循环按声明长推进 `readed`,一帧拆两段 TCP 到达时后半段进新缓冲、前半段已弃(WZServer.cs:110-134;MuEmu 自身缺陷,不作主侧判据,只作分帧对照观察)。GS 侧 CSClient 收缓冲 1024B 同形。
- 主侧:JS 链专用 JoinLinkSendQueue(512KiB 有界、单写者);客户端面跨 recv 累积器 + TryPeek/TryRead 挂起态 + 0x2400 收缓冲;无积压直写 + 0x800 门。

### 2.4 配置系统

- MuEmu:`configuration.xml`(XmlSerializer,根 ConnectServer:apiKey / IP / IPChat / DataBase{IP,Name,User,Password},CSConfigDto.cs:10-27);缺文件时 `fillFile` 反射逐属性**控制台问答生成**并回写(Program.cs:53-62,104-128;XmlSaver)。**TCP 44405/Chat 55980 端口硬编码**(Program.cs:79-80)。CS 自己开 MySQL 连接串做 Gens 排名(Program.cs:75,148-194)。
- 主侧:`ConnectServer.ini`([ConnectServerInfo],键名对齐 S21 原生 .rdata,IniDocument 按 GetPrivateProfile 实测语义复刻)+ `ServerList.dat`(MemScript 六列词法)+ `BannedIpList.txt`(运营扩展);2s mtime 热重载;runtime/status.json、stop.request、CLI。**无 DB 面**(S21 原生确无,总账 §〇)。

### 2.5 日志系统

- MuEmu:Serilog 单流 `ConnectServer.txt` + 控制台模板 `[Level SourceContext] Message`(Program.cs:44-51);无封包日志、无原生行格式。
- 主侧:`ServerLog` 双流 `LOG\yyyy-MM-dd.txt` + `PACKET_LOG\yyyy-MM-dd.txt`,行格式 `HH:mm:ss <text>`、CP936 落盘、跨日同换(ServerLog.cs:41-100);PACKET_LOG 双流与行格式均为 S21 原生行为。

### 2.6 结构继承关系(哪些形状源自 MuEmu 谱系)

**看不出继承,判"无谱系承袭"。** 依据:①主侧每个回帧/闸门都有 S21 原生伪码出处(源码注释逐条引用 sub_1400xxxxx 取证册),而 MuEmu 特有面(令牌注册、好友中继、Gens、Chat 监听、动态列表、SS0 变体)在主侧**零痕迹**;②主侧独有面(HWID/AntiDDos/UDP 心跳/JS 链/A8/静态列表/寿命踢线)在 MuEmu 同样零痕迹——若存在承袭,不可能两侧互为空集;③组帧技术代差:MuEmu 是 BlubLib 契约反射(Packet.cs:357-437),主侧是逐字节手组,无共同代码形状。两侧重合的形状——欢迎帧 C1 04 00 01、C2 F4 06 条目 4B、22B C1 F4 03、GS 周期上报负载+过期除名——均为 **MU 协议族公共骨架**(S12/S9.5/S21 原生同样具备),不是 MuEmu 谱系特征。MuEmu 的参照价值=同语言独立实现,可互证"协议族语义",不可当"同源旁支"。

## 三、功能面对照

### 面 1:TCP 接入与分帧

| 项 | MuEmu-CS | 主侧(S21 重写) |
|---|---|---|
| 受理 | TcpListener→AcceptSocketAsync→FreeIndex(1..999)满则 "All index are in use" 断开;无每 IP 门、无封禁(WZServer.cs:72-89,158-169) | AntiDDos→MaxIp→10k 槽三门序,失败回滚计数(ConnectServerHost.cs:488-574) |
| 欢迎帧 | OnConnect 即发 SConnectResult(1)→线字节 `C1 04 00 01`(WZConnectServer.cs:21-26;编码:Join=0xFF00 单字节 opcode 被体首字节覆盖,Packet.cs:383-397) | `C1 04 00 01` 字面量(ClientSession.cs:105) |
| 分帧 | C1/C3 单字节长、C2/C4 双字节长;非 C1..C4 抛异常断连;<3B 抛异常;C3/C4 先 SimpleModulus 解码+串号校验;未知 opcode **log 后丢弃不断连**(Packet.cs:211-327,304-323;WZServer.cs:258-265) | C1/C2 前缀门(不符=type4 硬封)+size∈[3,0x800] 门+白名单+限流+TryRead 挂起;剩余压缩+5s 半帧期限(ClientSession.cs:232-336,574-600) |
| 0 字节/FIN | EndReceive 0 → Disconnect(WZServer.cs:102-106) | read==0 → 断连审计分型(ClientSession.cs:134-143) |
| 连接寿命 | 无任何踢线 | 300s 绝对寿命+30s 扫掠(S21 原生 timer 'f')(ConnectServerHost.cs:1035-1086) |

**判定:等价替代**(受理/欢迎帧/分帧/关闭同形;分帧头族与白名单差异=主侧对齐 S21 原生,MuEmu 侧记参照系差异;MuEmu 残帧跨 recv 丢失属其自身缺陷,不作主侧判据)。

### 面 2:版本与公告

- MuEmu:**无此面**。OPCodes.cs 无 0x05,MainServices 无版本处理器,无 C1 A8、无 News 面;客户端版本闸完全不存在。
- 主侧:0x05→匹配回 `C1 04 02 01`、失配回 168B `C1 A8`(四段 XOR{FC,CF,AB}+FTPPort 明文孤岛+五 ini 字段 CP936)、未配置=闸关+告警、E-13 enabledType2(ClientSession.cs:492-563;VersionMismatchFrame.cs:62-113;ConnectServerHost.cs:390-412)。

**判定:主侧独有**(S21 原生行为;MuEmu 架构里版本检查不存在,登录侧 AuthServices 在 GS)。

### 面 3:服务器列表与选服(特别核查 ②)

- MuEmu:列表**纯动态**——GS 拨 44405 发 CRegistryReq(Index u16+Address16+Port+Show+Token16+Name16+Type)=57B(ServerManager.cs:47-64;Services\C2S.cs:26-51),token=configuration.xml apiKey 校验失败只记 Error 不注册;F4 06/F4 02 请求→`Servers.Where(Visible)`→ServerDto{Index u16,Load,Type}→C2 F4 06(MainServices.cs:18-38;S2C.cs:25-69);F4 03(请求 Index u16)→GetServer→22B C1 F4 03(Address16+Port u16LE),**无任何闸**、查无键抛 KeyNotFoundException→OnRecv catch→断连(MainServices.cs:40-50;WZServer.cs:150-155);GS 注册成功后把新列表**主动推给所有已连客户端**(MainServices.cs:55-57);过期=30s 无 KeepAlive 且 Visible 才清(ServerManager.cs:113-132——HIDE 服永不清,属其自身怪癖)。
- 主侧:静态 ServerList.dat 六列词法装载+2s 热重载+失败保留旧表;VisibleServers=SHOW+GS 心跳在线+code 升序+JS 双门;C2 F4 06+非空 8B 伴随帧+>510 条改 8B 过载帧;F4 03 单字节 code,五重闸后回 22B C1 16 F4 03,查无静默(ClientSession.cs:608-741;ConnectServerHost.cs:164-272)。

**判定:等价替代**,其中:
- F4 06 条目 4B 布局(u16LE code + load + 服型)两侧一致;**第 4 字节:MuEmu 填 GS 注册声明的 Type(GS 侧 `PVP?0:1`,CSClient.cs:63),主侧曾硬编码 0** → **差异(已登记-A-5;2026-11-04 已落码闭合:第 4 字节=entry.PasiveServer,换位断言+wire 复跑同形,剩真客户端对拍,见总账 §二)**,MuEmu 构成第三条独立谱系互证(S12 btPlayType、S21 原生 type@53、MuEmu Type);
- 列表来源(动态注册 vs 静态文件)= 参照系差异(架构级);
- 请求变体 F4 02(MuEmu 有)主侧白名单不收(S21 原生)= 对方独有(旧代兼容面);
- 注册即广播列表、F4 03 无闸直回、查无断连 = 参照系差异;JS 门/伴随帧/过载帧/热重载 = 主侧独有。

### 面 4:心跳与门控(特别核查 ④)

- MuEmu:**无 UDP 面**。GS 心跳走 TCP:KeepAlive(F4 11 族,Index u16+Load+Token16)每 10s 经注册连接上报,Keep 校验 token 后刷 LastPush/Load(ServerManager.cs:88-101;GS 侧 CSClient.cs:67-77);老化 30s 且只清 Visible 服(见面 3);无 JS 心跳(无 JS)。
- 主侧:UDP 55557 只收不回:0x01 GS 16B(code u16@4、load@6、4×u16 统计)+0x02 JS 心跳(load dword@4);4096B 累积器+帧循环+重绑降级;10s 老化+上下线状态日志;可选 HeartbeatAllowList 源门(ConnectServerHost.cs:745-858,954-1004;UdpFrameReader.cs)。

**判定:等价替代(GS 心跳语义)**——"GS 周期上报负载→过期除名→喂列表"结构同构,传输面(TCP+token vs UDP 无鉴权)与窗口(10s/30s)属参照系/常量;**JS 心跳=主侧独有**;UDP 面 MuEmu 完全没有,如实记 MuEmu 独有方向为空。

### 面 5:CS→JS(JoinServer)链(特别核查 ①)

- MuEmu:**无 JoinServer 概念**——grep 全仓 `JoinServer` 0 命中;CS 两个监听(44405 客户端/GS、55980 Chat)都是入站,零出站拨号;登录在 GS 内(MuEmu\Network\AuthServices.cs,MU.Network.Auth)。与主侧 JoinLink 最接近的只是**方向相反**的 GS→CS 注册连接(CSClient.cs),不构成对应。
- 主侧:真实 TCP 拨号+1..30s 有界退避+512KiB 有界队列+JS 入站 log-and-drop+首次 HWID 93B `C1 5D 50` 转发+列表/选服 JS 双门+busy 日志(ConnectServerHost.JoinLink.cs:22-154;ConnectServerHost.cs:184-185,1193-1205)。

**判定:主侧独有**(S21 原生行为,总账 §一 CS→JS 行)。特别核查①定案:MuEmu 无 JS 链可对,主侧 JoinLink 拨号+93B HWID 形状在 MuEmu 中无对应物。

### 面 6:准入与防护(特别核查 ④⑤)

- MuEmu:仅两道弱闸——①会话索引池 999 满(FreeIndex);②C3/C4 串号校验 IsValidSerial(WZServer.cs:258-265,CSEmu 实况走不到)。**无每 IP 并发门、无限流、无封禁表、无 HWID、无封禁文件**。
- 主侧:AntiDdosGuard 全套(per-IP 记录、type0 累计 6 连硬封梯子、type1/2 跳 strike、type3 软封/type4 硬封、HWID 登记、BannedIpList.txt)+TryAdmitIp 并发门+每槽 1s 限流+帧白名单(AntiDdosGuard.cs:203-390;ClientSession.cs:298-345,574-600)。

**判定:主侧独有**(S21 原生;特别核查⑤:主侧 HWID 登记、JoinLink 有界队列、AntiDDos 三门在 MuEmu 中**完全无对应**,这是参照系差异的重点面——MuEmu 印证这三组结构不是 MU 通用件,而是 MUDevs S21 自有防护/链路设计,主侧复刻正确性只能靠 S21 原生伪码自证,不能靠 MuEmu 旁证)。

### 面 7:配置与运维

- MuEmu:configuration.xml(4 键组)+首跑交互生成+回写;端口硬编码;CS 进程内嵌 MySQL(Gens 排名整点任务 0/2/8/12/18/22 时,Program.cs:130-198);控制台 exit/quit/stop 停机;无热重载、无状态外露。
- 主侧:ConnectServer.ini 20+ 键(原生键面)+ServerList.dat 热重载+runtime/status.json 500ms 脏写+stop.request 优雅停止+CLI 参数+后台 Supervise。

**判定:等价替代(配置/停机通道)**——XML vs INI 为参照系(格式不判差);Gens/DB 面 = **MuEmu 独有**(参照系差异,S21 原生无 DB 面,不进缺口分母);status/stop/CLI = 主侧独有运维扩展。

### 面 8:日志

- MuEmu:Serilog 单流+控制台,无封包日志,无断连审计分型(断连只有 "Client at Index N closed" 一行,WZServer.cs:67)。
- 主侧:双流 LOG/PACKET_LOG、原生行格式、CP936、断连分型审计+DisconnectLog 开关(ServerLog.cs:41-112;ConnectServerHost.cs:939-947)。

**判定:等价替代(日志)**;PACKET_LOG 双流/断连审计分型 = 主侧独有(S21 原生)。

### 加密面(特别核查 ③,附于面 1/6)

- MuEmu:SimpleModulus **完整实现**(密钥文件加载+XOR 保护钥,SimpleModulus.cs:11-80+)并接进解码器 C3/C4 路径(Packet.cs:248-266),但 **CSEmu 从不调用 LoadEncryptionKey/LoadDecryptionKey**(全仓仅 GS 侧 MuEmu\Program.cs:152-153 装载 Dec1.dat/Enc2.dat;CS 进程为独立进程,s_enc/s_dec 为 null)→ CS 的 C3/C4 路径实际不可达;PacketEncrypt(Rijndael ECB)每连接构造但 `useRijndael=false` 未启用(WZClient.cs:217-233;Program.cs:81-82)。实况:两侧客户端面同为**明文 C1/C2**。
- 主侧:无分组加密;仅 HWID XOR{FD,48,FF} 与 A8 XOR{FC,CF,AB} 化妆;C3/C4 前缀直接 type4 硬封(S21 原生)。

**判定:对方独有(死代码/未启用装置)**;两侧 CS 实况加密面一致(均明文)→ 功能面无差。

## 四、逐函数对应台账

说明:主侧 key=`文件::类::成员`。匹配依据缩写:动作=同一业务动作,协议=同一协议族,结构=结构等价(帧布局/字段序),无对手=MuEmu 无该职责。行号格式 `主 行 / Mu 行`。MuEmu 行号默认指 CSEmu\ 下文件,WebZen 底座行号标注 `WZ`。台架行归并见末尾。

### 4.1 Program.cs(6)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| Program.cs::Program::Main | Program.cs::Program::Main | 动作(进程装配:日志→配置→监听→后台) | 等价替代(MuEmu 多 Chat 第二监听+Gens 线程+DB 串;主侧多 UDP/JS 链/运维环) | Program.cs:7-135 / Program.cs:42-102 |
| Program.cs::Program::GetStringArgument | 无 | 无对手 | 主侧独有 | Program.cs:137-148 |
| Program.cs::Program::GetInt32Argument | 无 | 无对手 | 主侧独有 | Program.cs:150-151 |
| Program.cs::Program::ObserveStopMonitorAsync | 无 | 无对手 | 主侧独有 | Program.cs:153-163 |
| Program.cs::Program::MonitorStopRequestAsync | Program.cs::Main 的控制台停机循环 | 动作(运维停止通道) | 等价替代(stop.request 文件面板 vs 控制台 exit/quit/stop) | Program.cs:165-218 / Program.cs:89-99 |
| Program.cs::Program::TryDelete | 无 | 无对手 | 主侧独有 | Program.cs:220-232 |

### 4.2 IniDocument.cs(6)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| IniDocument.cs::IniDocument::Load | XmlManagement.cs::XmlManagement::XmlLoader(+CSConfigDto 反序列化) | 动作(配置装载) | 等价替代(XML 强类型 vs INI 词法;键面参照系) | IniDocument.cs:38-91 / XmlManagement.cs:11-16 |
| ::Get | (XmlSerializer 属性访问,无查表) | 动作(键读取) | 等价替代 | IniDocument.cs:93-94 |
| ::GetInt32 | 无(强类型 XML 无数值口径问题) | 无对手 | 主侧独有 | IniDocument.cs:96-97 |
| ::TryParseNativeInteger | 无 | 无对手(Windows GetPrivateProfileInt 口径复刻) | 主侧独有 | IniDocument.cs:106-161 |
| ::GetBoolean | 无 | 无对手 | 主侧独有 | IniDocument.cs:163-164 |
| ::GetStrictBoolean | 无 | 无对手 | 主侧独有 | IniDocument.cs:174-175 |

### 4.3 ConnectServerOptions.cs(32)

| 主侧 key | MuEmu 对应 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| ConnectServerOptions.cs::ConnectServerOptions::ConnectServerPortTcp | 无键——端口硬编码 44405 | 动作(CS TCP 端口) | 等价替代(可配 vs 硬编码=参照系;值同不判) | Options.cs:13 / Program.cs:79 |
| ::ConnectServerPortUdp | 无(MuEmu 无 UDP 面) | 无对手 | 主侧独有 | Options.cs:16 |
| ::MaxIpConnection | 无(仅索引池 999) | 无对手 | 主侧独有 | Options.cs:29 |
| ::MaxPacketPerSecond | 无 | 无对手 | 主侧独有 | Options.cs:31 |
| ::UseControlIp | 无 | 无对手 | 主侧独有 | Options.cs:36 |
| ::JoinServerAddress | 无(无 JS) | 无对手 | 主侧独有 | Options.cs:39 |
| ::JoinServerPort | 无 | 无对手 | 主侧独有 | Options.cs:40 |
| ::ConnectServerOdbc | XML\CSConfigDto.cs::CSDataBaseDto(IP/Name/User/Password) | 动作(DB 关联键) | 等价替代(主侧仅存键不连库=S21 原生无 DB 面;MuEmu 真连 MySQL=对方独有面) | Options.cs:43 / CSConfigDto.cs:20-27 |
| ::ServerListPath | 无(列表纯动态) | 无对手 | 主侧独有 | Options.cs:46 |
| ::BannedIpListPath | 无 | 无对手 | 主侧独有 | Options.cs:56 |
| ::AntiDdosAutoBan | 无 | 无对手 | 主侧独有 | Options.cs:72 |
| ::RequireJoinServerForList | 无 | 无对手 | 主侧独有 | Options.cs:79 |
| ::DisconnectLog | 无 | 无对手 | 主侧独有 | Options.cs:89 |
| ::VersionFile | 无(无 A8 面) | 无对手 | 主侧独有 | Options.cs:95 |
| ::HostUrl | 无 | 无对手 | 主侧独有 | Options.cs:100 |
| ::FtpPort | 无 | 无对手 | 主侧独有 | Options.cs:107 |
| ::FtpLogin | 无 | 无对手 | 主侧独有 | Options.cs:110 |
| ::FtpPasswd | 无 | 无对手 | 主侧独有 | Options.cs:113 |
| ::AntiDdosLog | 无 | 无对手 | 主侧独有 | Options.cs:122 |
| ::LauncherWebzenEnabledFristConnection | 无 | 无对手 | 主侧独有 | Options.cs:132 |
| ::HeartbeatAllowList | 无 | 无对手 | 主侧独有 | Options.cs:144 |
| ::ProtocolPacketSizeLimit(const 0x800) | WZ 收缓冲 2048(WZ WZServer.cs:176,无显式门) | 结构(帧长上限) | 等价替代(常量差不判;MuEmu 无出站门) | Options.cs:186 / WZ WZServer.cs:176 |
| ::MaximumPacketSize | 无 | 无对手 | 主侧独有 | Options.cs:189 |
| ::Version | 无 | 无对手 | 主侧独有 | Options.cs:197 |
| ::VersionMismatchBodyHex | 无 | 无对手 | 主侧独有 | Options.cs:212 |
| ::VersionHasExtraSegments | 无 | 无对手 | 主侧独有 | Options.cs:303 |
| ::ParseHeartbeatAllowList | 无 | 无对手 | 主侧独有 | Options.cs:149-163 |
| ::IsUdpSourceAllowed | 无 | 无对手 | 主侧独有 | Options.cs:167-171 |
| ::ParseVersionMismatchBody | 无 | 无对手 | 主侧独有 | Options.cs:219-243 |
| ::ParseVersion | 无 | 无对手 | 主侧独有 | Options.cs:246-299 |
| ::Load | Program::Main 的配置装配段(XmlLoader+连接串+监听) | 动作(配置装配) | 等价替代 | Options.cs:305-355 / Program.cs:53-87 |

### 4.4 ServerLog.cs(7)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| ServerLog.cs::ServerLog::.ctor | Program::Main 的 Serilog LoggerConfiguration | 动作(日志装配:文件+控制台) | 等价替代(Serilog 单流 vs 双流 CP936=S21 原生) | ServerLog.cs:41-53 / Program.cs:44-51 |
| ::Info | Serilog Information | 动作(信息行) | 等价替代 | ServerLog.cs:57 |
| ::Warn | Serilog Warning/Error | 动作(告警行) | 等价替代 | ServerLog.cs:59 |
| ::Packet | 无(无封包日志流) | 无对手 | 主侧独有 | ServerLog.cs:61 |
| ::Write | Serilog sink 落盘 | 动作(锁内写盘+换日) | 等价替代(MuEmu 无按日换档,框架自管) | ServerLog.cs:63-91 |
| ::Open | Serilog WriteTo.File | 动作(开流) | 等价替代 | ServerLog.cs:95-100 |
| ::Dispose | (Serilog 自管理) | 动作(关流) | 等价替代 | ServerLog.cs:102-112 |

### 4.5 AntiDdosGuard.cs(12)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| AntiDdosGuard.cs::PerIpRecord(记录类型) | 无(MuEmu 无每 IP 记录) | 无对手 | 主侧独有 | AntiDdosGuard.cs:12-45 |
| ::AntiDdosGuard::常量族(HardBan/SoftBan/HardwareId/Allowed/LadderLimit) | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:79-99 |
| ::Count | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:113 |
| ::ParseBanLine | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:117-157 |
| ::Load | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:160-197 |
| ::Admit | WZ WZServer::AcceptClients 的 FreeIndex 检查段(满则断开) | 动作(受理闸) | 等价替代(MuEmu 唯一受理闸=索引池;无 IP/梯子/封禁面) | AntiDdosGuard.cs:203-265 / WZ WZServer.cs:76-83 |
| ::RegisterHardwareId | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:274-306 |
| ::AllowHardwareId | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:317-328 |
| ::NoteViolation | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:335-348 |
| ::DumpConnection | 无 | 无对手 | 主侧独有 | AntiDdosGuard.cs:351-363 |
| ::PeekEnabledType / ::EvaluateLadder | —— | 台架钩子 | 台架(不计) | AntiDdosGuard.cs:367-390 |

### 4.6 ClientSession.cs(29)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| ClientSession.cs::ClientSession::常量族(0x800 出站门/5s 半帧期限) | 无显式门(收缓冲 2048) | 结构(出站/收门) | 等价替代(MuEmu 超长帧照发) | ClientSession.cs:20-21 |
| ::Hwid | 无 | 无对手 | 主侧独有 | ClientSession.cs:49 |
| ::LastActivityTicks | 无(无活跃刻度) | 无对手 | 主侧独有 | ClientSession.cs:52 |
| ::ConnectTicks | 无(无寿命) | 无对手 | 主侧独有 | ClientSession.cs:57 |
| ::IsDisposed | WZ WZClient::Closed(WZ WZServer.cs:186) | 动作(连接存活标志) | 一致 | ClientSession.cs:90 |
| ::SimulatedSendFailures | —— | 台架注入 | 台架(不计) | ClientSession.cs:92 |
| ::HwidOrNone | 无 | 无对手 | 主侧独有 | ClientSession.cs:96 |
| ::ClientSession::.ctor | Network\CSSession.cs::CSSession::.ctor(+WZ WZClient::.ctor 构造 Rijndael 装置未用) | 动作(会话构造:固化连接/IP/时刻) | 等价替代 | ClientSession.cs:59-81 / CSSession.cs:11-13、WZ WZServer.cs:217-233 |
| ::Address | WZ WZClient._sock RemoteEndPoint(框架内) | 动作 | 一致 | ClientSession.cs:83 |
| ::Index | WZ WZClient::ID(FreeIndex 分配) | 动作(槽位号,日志用) | 一致 | ClientSession.cs:86 / WZ WZServer.cs:77 |
| ::RunAsync | WZ WZServer::OnRecv(收→解帧→派发→断连) | 动作(连接主循环) | 等价替代(APM 回调+async void vs await 循环;MuEmu 残帧跨 recv 丢失=其自身缺陷,不作判据) | ClientSession.cs:98-223 / WZ WZServer.cs:91-156 |
| ::ProcessBufferedFramesAsync | WZ WZPacketDecoderSimple::Decode 帧循环 | 协议(分帧+尺寸门+派发) | 等价替代(主侧 C1/C2 前缀门+白名单+限流=S21 原生;MuEmu 收 C1..C4、未知码 log+drop 不断连=参照系) | ClientSession.cs:232-336 / WZ Packet.cs:211-327 |
| ::IsWhitelisted | 无(无白名单) | 无对手(S21 原生白名单) | 主侧独有 | ClientSession.cs:338-345 |
| ::LogSizeError | Decode 的 "Invalid Packet size" 异常路径 | 动作(尺寸错误处置) | 等价替代(MuEmu 抛异常→OnRecv catch 断连;主侧原生 [1]/[2] 行+断连) | ClientSession.cs:352-359 / WZ Packet.cs:283-287 |
| ::HandleFrameAsync | Services\MainServices.cs 各 Handler | 协议(派发中心;重叠面仅 F4 03/06) | 等价替代(0x01/0x05/0xFE 分支=主侧独有;C2 死分支注记为 S21 原生) | ClientSession.cs:361-432 / MainServices.cs:13-78 |
| ::LogHardwareId | 无 | 无对手 | 主侧独有 | ClientSession.cs:434-462 |
| ::TryDecodeHardwareId | 无 | 无对手(HWID XOR{FD,48,FF}+GUID 正则=S21 原生) | 主侧独有 | ClientSession.cs:466-490 |
| ::HandleVersionCheckAsync | 无(MuEmu 无 0x05 版本闸与 C1 A8) | 无对手 | 主侧独有 | ClientSession.cs:492-563 |
| ::IsClientFaceHeader | —— | 台架测试钩子 | 台架(不计) | ClientSession.cs:571-572 |
| ::CheckRateLimit | 无 | 无对手 | 主侧独有 | ClientSession.cs:574-586 |
| ::EvaluateRateWindow | —— | 台架测试纯函数 | 台架(不计) | ClientSession.cs:590-600 |
| ::TryBuildServerListPacket | Services\S2C.cs::SServerList 组帧(CountH/CountL+List)+MainServices::ServerListHandler 投影 | 协议(C2 F4 06,条目 4B=u16LE+load+type) | 差异(已登记-A-5 → 2026-11-04 落码闭合)(条目第 4 字节:MuEmu 填 GS 注册 Type,主侧现写 entry.PasiveServer;其余布局同族) | ClientSession.cs:608-639 / S2C.cs:25-46、ServerDto.cs:8-19 |
| ::ServerListOverloadReply | 无 | 无对手(>510 过载帧=S21 原生探针定案) | 主侧独有 | ClientSession.cs:646-647 |
| ::SendServerListAsync | Services\MainServices.cs::MainServices::ServerListHandler(CServerList) | 协议(F4 06 列表下发) | 等价替代(两侧均回空列表不断连;伴随帧/过载帧/JS 双门=主侧独有) | ClientSession.cs:649-684 / MainServices.cs:29-38 |
| ::SendConnectionInfoAsync | Services\MainServices.cs::MainServices::ServerInfoHandler | 协议(F4 03 选服) | 等价替代(MuEmu 无闸直回、查无抛异常断连;主侧五重闸+静默=S21 原生;请求 code 字节 u16 vs u8=跨代帧长不判) | ClientSession.cs:686-718 / MainServices.cs:40-50 |
| ::BuildConnectionInfoPacket | Services\S2C.cs::SServerInfo 契约(btAddress[16]+Port u16LE) | 结构(22B C1 F4 03) | 一致(线布局逐字节同族;主侧 15B+NUL 截断=原生 strcpy_s 口径) | ClientSession.cs:726-741 / S2C.cs:71-90 |
| ::WriteAsync | WZ WZClient::Send + CSSession::SendAsync | 动作(出站发送+失败断连) | 等价替代(0x800 门=主侧独有;MuEmu 无上限) | ClientSession.cs:743-789 / CSSession.cs:15-18、WZ WZServer.cs:240-251 |
| ::TryDispose | WZ WZClient::Disconnect + WZ WZServer::OnDisconnect | 动作(幂等关闭+摘表) | 等价替代(MuEmu FirstOrDefault 摘表) | ClientSession.cs:796-821 / WZ WZServer.cs:65-70,267-277 |
| ::Dispose | 同上 | 动作 | 一致 | ClientSession.cs:823 |

### 4.7 ServerListEntry.cs(18)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| ServerListEntry.cs::ServerListEntry::ServerCode | ServerManager.cs::ServerInfo::Index | 动作(列表键) | 一致 | ServerListEntry.cs:18 / ServerManager.cs:13 |
| ::PasiveServer | ServerManager.cs::ServerInfo::Type(语义对应:服型字节;主侧现写入条目第 4 字节=A-5 已落码闭合 2026-11-04) | 动作 | 等价替代 | ServerListEntry.cs:22 / ServerManager.cs:20 |
| ::ServerName | ServerInfo::Name | 动作(服名) | 一致(两侧均不下发进列表帧=原生口径) | ServerListEntry.cs:25 / ServerManager.cs:15 |
| ::ServerAddress | ServerInfo::Address | 动作(选服地址) | 一致 | ServerListEntry.cs:28 / ServerManager.cs:14 |
| ::ServerPort | ServerInfo::Port | 动作 | 一致 | ServerListEntry.cs:30 / ServerManager.cs:16 |
| ::ServerType | ServerInfo::Visible | 动作(SHOW/HIDE 来源) | 等价替代(静态文件列 vs 注册 Show 标志) | ServerListEntry.cs:33 / ServerManager.cs:19 |
| ::Visible | ServerListHandler 的 Where(x.Visible) 过滤 | 动作(上架判定) | 一致(主侧 SHOW 大小写敏感=原生 j_strcmp) | ServerListEntry.cs:37 / MainServices.cs:32 |
| ::LoadPercentage | ServerInfo::Load | 动作(列表负载字节) | 等价替代(同为心跳喂入) | ServerListEntry.cs:40 / ServerManager.cs:17 |
| ServerListEntry.cs::ServerListParser::Parse | ServerManager::Register(条目进入注册表) | 动作(列表条目来源) | 等价替代(静态词法装载 vs 动态注册=参照系;重复 code 首条胜出 vs Add 抛异常) | ServerListEntry.cs:74-136 / ServerManager.cs:47-64 |
| ::TruncateToBytes | SServerInfo btAddress[16] 定长序列化 | 结构(地址 16B 窗口) | 一致 | ServerListEntry.cs:139-161 / S2C.cs:74-79 |
| ::NextToken | 无(MuEmu 无文件词法器) | 无对手 | 主侧独有 | ServerListEntry.cs:163-173 |
| ::Tokenize | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:181-252 |
| ::IsNumberStart | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:256-257 |
| ::IsNumberBody | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:259-260 |
| ::IsAlphaStart | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:262-263 |
| ::IsAlphaBody | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:265-266 |
| ::TryParseNativeNumber | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:278-336 |
| ::ReadAllTextNative | 无 | 无对手 | 主侧独有 | ServerListEntry.cs:347-376 |

### 4.8 ConnectServerHost.cs(45)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| ConnectServerHost.cs::ConnectServerHost::常量族(10s 心跳/10k 槽/300s 寿命) | 无对应常量面(30s 老化/999 索引/无寿命) | 无对手(常量差不判) | 主侧独有(寿命面=S21 原生) | ConnectServerHost.cs:23-37 |
| ::GsHeartbeat(记录) | ServerManager.cs::ServerInfo(LastPush/Load) | 结构(心跳快照载体) | 等价替代 | ConnectServerHost.cs:111 / ServerManager.cs:17-18 |
| ::.ctor | WZConnectServer::.ctor + ServerManager::.ctor(监听+表) | 动作(宿主构造) | 等价替代 | ConnectServerHost.cs:113-130 / WZConnectServer.cs:15-19、ServerManager.cs:32-36 |
| ::Options / ::Log | (MuEmu 经 Program 静态直引) | 动作(配置/日志透出) | 等价替代 | ConnectServerHost.cs:132-134 |
| ::AntiDdos / ::UdpListening / ::SimulatedAcceptFailures / ::SessionAdmissionHook / ::RegisterTestSession | —— | 台架钩子 | 台架(不计) | ConnectServerHost.cs:88-109,139,146-149 |
| ::VisibleServers | MainServices::ServerListHandler 的 Where(Visible) 投影 | 动作(列表可见集) | 等价替代(主侧 JS 双门+code 升序=S21 原生;MuEmu 无门无排序保证) | ConnectServerHost.cs:164-182 / MainServices.cs:31-34 |
| ::JoinServerAllowsClientRequests | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:184-185 |
| ::LoadServerList | 无(无列表文件) | 无对手 | 主侧独有 | ConnectServerHost.cs:187-272 |
| ::ResolveServerListPath / ::ResolvePath | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:274-277 |
| ::GetServer | ServerManager::GetServer | 动作(按 code 查表) | 一致(MuEmu 查无抛 KeyNotFound=其自身口径,主侧 null) | ConnectServerHost.cs:279-280 / ServerManager.cs:105-111 |
| ::IsServerOnline | ServerManager::GetServerList 的 30s 超时筛选 | 动作(心跳新鲜判定) | 一致(10s/30s 常量差不判;MuEmu 漏清 HIDE 服=其自身怪癖) | ConnectServerHost.cs:285-287 / ServerManager.cs:113-132 |
| ::IsJoinServerOnline | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:289-291 |
| ::JoinServerLoad | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:293 |
| ::GetLoad | ServerManager::Keep 的 Load 刷新段 | 动作(列表负载来源) | 一致 | ConnectServerHost.cs:297-301 / ServerManager.cs:96-100 |
| ::RunAsync | WZ WZServer::Initialize + Program::Main 装配段 | 动作(宿主总入口) | 等价替代 | ConnectServerHost.cs:303-346 / WZ WZServer.cs:47-60 |
| ::Supervise | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:356-382 |
| ::LogVersionGate | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:390-412 |
| ::AcceptLoopAsync | WZ WZServer::AcceptClients | 动作(受理循环:失败关闭续跑) | 一致(MuEmu 索引满断开同形) | ConnectServerHost.cs:414-481 / WZ WZServer.cs:72-89 |
| ::Describe | 无 | 无对手(日志格式化辅助) | 主侧独有 | ConnectServerHost.cs:483-484 |
| ::Admit | WZ AcceptClients 的 FreeIndex 检查+OnConnect 段 | 动作(受理三件套) | 等价替代(主侧三门序=AntiDDos/MaxIp/槽;MuEmu 仅槽) | ConnectServerHost.cs:488-574 / WZ WZServer.cs:76-87 |
| ::LogRejected | 无(拒绝仅 Logger.Error 一行) | 无对手 | 主侧独有 | ConnectServerHost.cs:582-611 |
| ::TryReserveSlot | WZ WZServer::FreeIndex | 动作(槽池容量门) | 等价替代(999 vs 10000 常量差不判) | ConnectServerHost.cs:621-627 / WZ WZServer.cs:158-169 |
| ::TryAdmitIp | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:637-650 |
| ::ReleaseIpSlot | WZ WZServer::OnDisconnect 摘表段 | 动作(断开回收) | 一致 | ConnectServerHost.cs:655-675 / WZ WZServer.cs:65-70 |
| ::GetIpCount | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:679-685 |
| ::SessionCount | WZ WZServer._clients.Count(Load 用) | 动作 | 一致 | ConnectServerHost.cs:688-697 / WZ WZServer.cs:35 |
| ::WatchServerListAsync | 无(无列表文件/热重载) | 无对手 | 主侧独有 | ConnectServerHost.cs:707-731 |
| ::ReceiveUdpAsync | 无(无 UDP 面) | 无对手 | 主侧独有 | ConnectServerHost.cs:745-792 |
| ::OnUdpHeaderError / ::OnUdpSizeError | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:794-798 |
| ::DispatchUdpFrame | ServerManager::Keep(+MainServices::KeepAliveHandler,TCP 承载) | 协议(GS 心跳喂表) | 等价替代(传输面 TCP vs UDP=参照系;0x02 JS 心跳分支=主侧独有) | ConnectServerHost.cs:806-858 / ServerManager.cs:88-101 |
| ::EnsureUdpClientAsync | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:865-914 |
| ::RentSlotIndex | WZ WZServer::FreeIndex | 动作(槽位号复用) | 等价替代 | ConnectServerHost.cs:918-926 / WZ WZServer.cs:158-169 |
| ::GetServerName | ServerInfo::Name 引用段 | 动作 | 一致 | ConnectServerHost.cs:930-931 |
| ::LogDisconnect | WZ WZServer::OnDisconnect 的 "Client at Index N closed" | 动作(断连日志) | 等价替代(主侧分型审计=主侧独有面) | ConnectServerHost.cs:939-947 / WZ WZServer.cs:67 |
| ::HeartbeatSweepAsync | ServerManager::GetServerList 的 deadServers 注销段 | 动作(心跳老化巡检) | 一致(触发时机:主侧 2s 定时 vs MuEmu 取列表时惰性) | ConnectServerHost.cs:954-962 / ServerManager.cs:113-132 |
| ::RefreshHeartbeatStates | 无(无上下线状态日志) | 无对手 | 主侧独有 | ConnectServerHost.cs:968-1004 |
| ::PruneRejectedLogs / ::RejectLogEntryCount | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:1007-1033 |
| ::IdleSweepAsync | 无(无寿命踢线) | 无对手(S21 原生 timer 'f') | 主侧独有 | ConnectServerHost.cs:1035-1046 |
| ::SweepIdleClients | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:1053-1086 |
| ::MarkStatusDirty / ::StatusWriterAsync / ::WriteRuntimeStatus | 无(状态无外露) | 无对手 | 主侧独有 | ConnectServerHost.cs:1098-1163 |
| ::OnHardwareIdRegistered | 无 | 无对手(S21 原生 HWID 登记族) | 主侧独有 | ConnectServerHost.cs:1177-1185 |
| ::LogJoinServerBusy | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:1193-1205 |
| ::NoteDisconnect / ::NoteViolation / ::AllowHardwareId | 无 | 无对手 | 主侧独有 | ConnectServerHost.cs:1209-1227 |
| ::OnClientDisconnected | WZConnectServer::OnDisconnect→ServerManager::Unregister(session) | 动作(摘槽+注销该 IP/GS) | 等价替代 | ConnectServerHost.cs:1229-1244 / WZConnectServer.cs:28-34、ServerManager.cs:79-86 |
| ::Dispose | Program::Main 退出段 thread.Abort() | 动作(关停) | 等价替代(主侧幂等+快照+有界等待;MuEmu 粗暴 Abort) | ConnectServerHost.cs:1246-1313 / Program.cs:101 |

### 4.9 ConnectServerHost.JoinLink.cs(7)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| JoinLink.cs::ConnectServerHost::JoinLinkConnected | 无(无出站链) | 无对手 | 主侧独有 | JoinLink.cs:12 |
| ::JoinRetryDelayMilliseconds | 无 | 无对手 | 主侧独有 | JoinLink.cs:16-17 |
| ::NextJoinFailureCount | 无 | 无对手 | 主侧独有 | JoinLink.cs:19-20 |
| ::JoinLinkLoopAsync | 无(MuEmu CS 零出站拨号;方向相反的 GS 侧 CSClient 不构成对应) | 无对手 | 主侧独有 | JoinLink.cs:22-62 |
| ::RunConnectedJoinLinkAsync | 无 | 无对手 | 主侧独有 | JoinLink.cs:64-102 |
| ::ReadJoinLinkAsync | 无(MuEmu GS 侧 CSClient::ReceiveCallback 为反向物) | 无对手 | 主侧独有 | JoinLink.cs:104-125 |
| ::ForwardHardwareId | 无(93B C1 5D 50=S21 原生) | 无对手 | 主侧独有 | JoinLink.cs:127-154 |

### 4.10 JoinLinkSendQueue.cs(5)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| JoinLinkSendQueue.cs::JoinLinkSendQueue::.ctor | 无(无 CS 出站队列) | 无对手 | 主侧独有 | JoinLinkSendQueue.cs:16-20 |
| ::PendingBytes | 无 | 无对手 | 主侧独有 | JoinLinkSendQueue.cs:22 |
| ::TryEnqueue | 无 | 无对手 | 主侧独有 | JoinLinkSendQueue.cs:24-34 |
| ::RunAsync | 无 | 无对手 | 主侧独有 | JoinLinkSendQueue.cs:36-56 |
| ::Close | 无 | 无对手 | 主侧独有 | JoinLinkSendQueue.cs:58-67 |

### 4.11 JoinLinkFrameReader.cs(2)/UdpFrameReader.cs(4)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| JoinLinkFrameReader.cs::JoinLinkFrameReader::BufferedBytes | 无 | 无对手 | 主侧独有 | JoinLinkFrameReader.cs:9 |
| ::Append | 无 | 无对手 | 主侧独有 | JoinLinkFrameReader.cs:11-40 |
| UdpFrameReader.cs::UdpFrameReader::BufferSize(const 4096) | 无(无 UDP 面) | 无对手 | 主侧独有 | UdpFrameReader.cs:41 |
| ::BufferedBytes | 无 | 无对手 | 主侧独有 | UdpFrameReader.cs:46 |
| ::Reset | 无 | 无对手 | 主侧独有 | UdpFrameReader.cs:49-53 |
| ::Append | 无 | 无对手 | 主侧独有 | UdpFrameReader.cs:61-156 |

### 4.12 VersionMismatchFrame.cs(5)

| 主侧 key | MuEmu 函数 | 依据 | 判定 | 证据 |
|---|---|---|---|---|
| VersionMismatchFrame.cs::VersionMismatchFrame::常量族(0xA8/162/密钥/段表) | 无(无 A8 面) | 无对手 | 主侧独有 | VersionMismatchFrame.cs:33-49 |
| ::BuildBody | 无 | 无对手 | 主侧独有 | VersionMismatchFrame.cs:62-72 |
| ::WriteFixed | 无 | 无对手 | 主侧独有 | VersionMismatchFrame.cs:74-85 |
| ::TryBuild | 无 | 无对手 | 主侧独有 | VersionMismatchFrame.cs:88-113 |
| ::ToHex | —— | 台架日志辅助 | 台架(不计) | VersionMismatchFrame.cs:116 |

### 4.13 台架归并(1 行)

| 范围 | 说明 |
|---|---|
| `src/SelfTest*.cs`、`src/TestJoinPeer.cs`、`src/IntegrationSelfTest.cs`(台架函数) | 台架:自检/集成测试/对端仿真,不参与生产协议路径,按作业规范不逐个对照;4.5-4.12 中标注"台架(不计)"的行为其生产侧测试钩子 |

**台账规模:178 行(生产成员 171 行逐条判定 + 台架钩子 7 行标注)+ 台架文件归并 1 行;其中 一致 20、等价替代 39、差异(已登记-A-5)1、主侧独有 111、台架 7。**

### 4.14 附:MuEmu 侧全函数去向小表

| MuEmu 函数(file::类::成员) | 去向(主侧) | 判定 |
|---|---|---|
| Program.cs::Program::Main | Program::Main + ConnectServerHost::RunAsync(装配段) | 等价替代 |
| Program.cs::Program::fillFile | 主侧无此面(交互式配置生成) | 主侧无此面(MuEmu 独有) |
| Program.cs::Program::SubSytem(+_classSuperior/_class) | 主侧无此面(Gens 排名+DB) | 主侧无此面(MuEmu 独有) |
| ServerManager.cs::ServerInfo(类,8 属性) | ServerListEntry | 等价替代(来源动态 vs 静态) |
| ServerManager::.ctor | ConnectServerHost::.ctor 状态段 | 等价替代 |
| ServerManager::Initialize | 主侧无此面(apiKey 单例) | 主侧无此面(MuEmu 独有) |
| ServerManager::Register | 主侧无此面(GS→CS 注册;主侧对应物=ServerList.dat 行+UDP 心跳) | 主侧无此面(MuEmu 独有) |
| ServerManager::Unregister(byte) | LoadServerList 重载清理/HeartbeatSweep 老化 | 等价替代 |
| ServerManager::Unregister(session) | ConnectServerHost::OnClientDisconnected | 等价替代 |
| ServerManager::Keep | ConnectServerHost::DispatchUdpFrame 0x01 分支 | 等价替代 |
| ServerManager::Servers | ConnectServerHost::VisibleServers | 等价替代 |
| ServerManager::GetServer | ConnectServerHost::GetServer | 一致 |
| ServerManager::GetServerList | VisibleServers+HeartbeatSweep(老化) | 等价替代 |
| ServerManager::BroadCast | 主侧无此面(GS 群发) | 主侧无此面(MuEmu 独有) |
| ClientManager.cs::AddServer/AddClient/RemClient/RemServer(4) | 主侧无此面(好友系统中继) | 主侧无此面(MuEmu 独有) |
| XmlManagement.cs::XmlLoader | IniDocument::Load(对应物) | 等价替代(格式参照系) |
| XmlManagement.cs::XmlSaver | 主侧无此面(不回写配置) | 主侧无此面(MuEmu 独有) |
| XML\CSConfigDto.cs::CSConfigDto | ConnectServerOptions::Load 键面 | 等价替代(键集参照系) |
| XML\CSConfigDto.cs::CSDataBaseDto | 主侧无此面(MySQL 连接) | 主侧无此面(MuEmu 独有) |
| Network\WZConnectServer.cs::.ctor | ConnectServerHost::.ctor | 等价替代 |
| Network\WZConnectServer.cs::OnConnect | ClientSession::RunAsync 欢迎帧段(ClientSession.cs:105) | 一致(C1 04 00 01) |
| Network\WZConnectServer.cs::OnDisconnect | ConnectServerHost::OnClientDisconnected | 等价替代 |
| Network\CSSession.cs::CSSession::.ctor | ClientSession::.ctor | 等价替代 |
| Network\CSSession.cs::CSSession::SendAsync | ClientSession::WriteAsync | 等价替代 |
| Network\CSSession.cs::CSSessionFactory::Create | Admit 内 new ClientSession | 等价替代 |
| Network\OPCodes.cs::MainOpCode | IsWhitelisted+HandleFrameAsync 派发表 | 等价替代(码号不判) |
| Network\OPCodes.cs::ChatOpCode | 主侧无此面 | 主侧无此面(MuEmu 独有,死) |
| Network\FilteredMessageHandler.cs::OnMessageReceived | ProcessBufferedFramesAsync 派发段 | 等价替代 |
| Network\FilteredMessageHandler.cs::AddHandler/RegisterRule(2) | 主侧无此面(白名单硬编码) | 主侧无此面(MuEmu 独有) |
| Network\WZChatServer.cs::.ctor/OnDisconnect(2) | 主侧无此面(Chat 监听) | 主侧无此面(MuEmu 独有) |
| Network\ChatManager.cs::Room/RoomMember/ChatManager(Initialize/CreateRoom/GetRoom) | 主侧无此面 | 主侧无此面(MuEmu 独有,死代码骨架) |
| Network\Services\MainServices.cs::ServerListHandler(CServerListS0) | 主侧无此面(F4 02 旧代变体;且 SServerListS0 重复登记 0x06F4 属其自身错位) | 主侧无此面(MuEmu 独有) |
| Network\Services\MainServices.cs::ServerListHandler(CServerList) | ClientSession::SendServerListAsync | 等价替代 |
| Network\Services\MainServices.cs::ServerInfoHandler | ClientSession::SendConnectionInfoAsync | 等价替代(闸门差见 §五 C4) |
| Network\Services\MainServices.cs::RegistryHandler | 主侧无此面(GS 注册+列表广播) | 主侧无此面(MuEmu 独有) |
| Network\Services\MainServices.cs::KeepAliveHandler | ConnectServerHost::DispatchUdpFrame(0x01) | 等价替代 |
| Network\Services\MainServices.cs::SCAdd/SCRem(2) | 主侧无此面(好友中继) | 主侧无此面(MuEmu 独有) |
| Network\Services\C2S.cs::CServerList/CServerListS0/CServerInfo/CKeepAlive(4 契约) | 主侧请求解析面(TryPeekClientFrameSize/Command+HandleFrameAsync) | 等价替代(契约反射 vs 手解析) |
| Network\Services\C2S.cs::CRegistryReq | 主侧无此面 | 主侧无此面(MuEmu 独有) |
| Network\Services\S2C.cs::SConnectResult | 欢迎帧字面量(ClientSession.cs:105) | 一致 |
| Network\Services\S2C.cs::SServerList/SServerListS0(2) | ClientSession::TryBuildServerListPacket | 差异(已登记-A-5 → 2026-11-04 落码闭合)(第 4 字节) |
| Network\Services\S2C.cs::SServerInfo | ClientSession::BuildConnectionInfoPacket | 一致(22B 同布局) |
| Network\Services\S2C.cs::SCAdd/SCChat/SCRem/CliRemDto(4) | 主侧无此面 | 主侧无此面(MuEmu 独有) |
| Network\Services\MainMessageFactory.cs::.ctor | IsWhitelisted/HandleFrameAsync 派发表 | 等价替代 |
| Network\Data\ServerDto.cs::ServerDto | TryBuildServerListPacket 条目 4B | 差异(已登记-A-5)(Type=GS 声明 vs 主侧 0) |
| Network\ChatServices\C2S.cs::CChatAuth(+Room)/ChatMessageFactory::.ctor/ChatServices::CChatAuth/S2C(4) | 主侧无此面(未注册进 Program,死代码) | 主侧无此面(MuEmu 独有,死) |
| WZ WZServer.cs::Initialize | ConnectServerHost::RunAsync 装配段 | 等价替代 |
| WZ WZServer.cs::AcceptClients | ConnectServerHost::AcceptLoopAsync | 一致(失败关闭续跑) |
| WZ WZServer.cs::OnRecv | ClientSession::RunAsync | 等价替代 |
| WZ WZServer.cs::FreeIndex | RentSlotIndex(+TryReserveSlot) | 等价替代 |
| WZ WZServer.cs::OnDisconnect | OnClientDisconnected 摘表段 | 等价替代 |
| WZ WZClient::.ctor/Recv/Received/Send(4) | ClientSession 读发面 | 等价替代 |
| WZ WZClient::IsValidSerial | 主侧无此面(C3/C4 串号校验) | 主侧无此面(MuEmu 独有) |
| WZ WZClient::Disconnect | ClientSession::TryDispose | 等价替代 |
| WZ Packet.cs::WZPacketDecoderSimple::Decode | ProcessBufferedFramesAsync 分帧段 | 等价替代 |
| WZ Packet.cs::WZPacketDecoder::Decode(Rijndael/StreamPacketEngine 路径) | 主侧无此面 | 主侧无此面(MuEmu 独有,CSEmu 未启用) |
| WZ Packet.cs::WZPacketEncoder::Encode | TryBuildServerListPacket/BuildConnectionInfoPacket/VersionMismatchFrame 组帧 | 等价替代 |
| WZ Packet.cs::WZPacketEncoderClient::Encode | 主侧无此面(客户端侧编码,GS 用) | 主侧无此面(MuEmu 独有) |
| WZ MessageFactory.cs::Register/GetOpCode/GetMessage/Contains*(6) | IsWhitelisted/HandleFrameAsync 派发表 | 等价替代 |
| WZ SimpleModulus.cs::Encoder/Encrypt/Decoder/LoadEncryptionKey/LoadDecryptionKey/LoadKey(6) | 主侧无此面(客户端面无分组加密) | 主侧无此面(MuEmu 独有;CS 进程未装钥匙,不可达) |
| WZ PacketEncrypt.cs::Encrypt/Decrypt(2) | 主侧无此面(Rijndael) | 主侧无此面(MuEmu 独有,useRijndael=false 未启用) |

MuEmu 侧去向计数:等价替代 24、一致 5、差异(已登记-A-5)2、主侧无此面(MuEmu 独有)28、其中死代码/未启用装置 8。

## 五、差异账

### A. MuEmu 有而主侧无 → [参照系差异|缺口候选]

| # | 项 | MuEmu 证据 | 主侧现状 | 判定 |
|---|---|---|---|---|
| A1 | GS→CS 注册+令牌面:CRegistryReq(57B,Index/Address16/Port/Show/Token16/Name16/Type)+CKeepAlive(10s)+apiKey 校验 | ServerManager.cs:38-64;Services\C2S.cs:26-51;MainServices.cs:52-64;GS 侧 CSClient.cs:27-77 | 主侧 GS 关系=UDP 心跳无鉴权+可选 HeartbeatAllowList;无注册协议 | **参照系差异**(架构反向:MuEmu GS 拨 CS 作客户端;令牌面可作可选增强,不进缺口分母) |
| A2 | 好友系统中继:SCAdd/SCRem/SCChat 经 CS 群发,ClientManager 维护每服在线名单 | ClientManager.cs:15-54;MainServices.cs:66-77;S2C.cs:92-130 | 无此面(S21 原生好友走 GS/DS,不经 CS) | **参照系差异**(MuEmu 自有业务中继) |
| A3 | Gens 阵营排名后台:CS 进程内连 MySQL,整点(0/2/8/12/18/22)重算杜普里安/瓦内特排名 | Program.cs:22-41,130-198 | 无此面(S21 原生确无 DB 面,总账 §〇) | **参照系差异** |
| A4 | Chat 第二监听(55980)+Chat 骨架:WZChatServer 与主监听共用 MainServices 处理器;ChatManager/ChatServices/ChatMessageFactory 未注册=死代码 | WZChatServer.cs:12-16;Program.cs:80-82;ChatManager.cs 全文 | 无此面 | **参照系差异**(骨架/死代码) |
| A5 | 列表主动推送:GS 注册成功即把新列表重发给全部已连客户端 | MainServices.cs:55-57 | 仅按请求应答 | **参照系差异** |
| A6 | C3/C4 加密变体面:SimpleModulus 解码+串号校验+Rijndael 装置(CS 进程未装钥匙、Rijndael 未启用=不可达) | WZ Packet.cs:248-266;WZ WZServer.cs:258-265;SimpleModulus.cs;PacketEncrypt.cs | C3/C4 前缀即 type4 硬封(S21 原生只认明文 C1/C2) | **参照系差异**(实况两侧同为明文;装置属 MuEmu 存货) |
| A7 | 首跑交互式配置生成(fillFile)+XML 回写(XmlSaver) | Program.cs:53-62,104-128;XmlManagement.cs:17-22 | ini 模板随发布,无交互生成 | **参照系差异**(运维附属) |
| A8 | F4 02 旧列表请求变体应答(SS0) | MainServices.cs:18-27;OPCodes.cs:17 | 白名单仅 F4 03/06(S21 原生) | **参照系差异**(旧代兼容面,S21 已抛弃) |

**A 组无缺口候选**:A1-A8 均为 MuEmu 架构/业务自有物,无一是 MU 客户端协议标准面的缺失(主侧已覆盖欢迎/版本/列表/选服/心跳全标准面)。

### B. 主侧有而 MuEmu 无(均为 S21 原生行为 → 主侧独有,不算缺口)

| # | 项 | 主侧证据 | MuEmu 现状 |
|---|---|---|---|
| B1 | 版本闸 0x05:C1 04 02 01 / 168B C1 A8(四段 XOR+明文孤岛+五 ini 字段)+未配置闸关+E-13 | ClientSession.cs:492-563;VersionMismatchFrame.cs:62-113;ConnectServerHost.cs:390-412 | 无 0x05 处理、无 A8、无公告 |
| B2 | HWID 0x01 FF 面:74B XOR{FD,48,FF}+GUID 正则+登记+93B C1 5D 50 转发 | ClientSession.cs:434-490;ConnectServerHost.cs:1177-1185;JoinLink.cs:127-154 | 无 HWID 概念 |
| B3 | AntiDDos 全套:per-IP 记录、type0-4、6 连硬封梯子、BannedIpList.txt、拒绝日志聚合 | AntiDdosGuard.cs:117-390;ConnectServerHost.cs:582-611 | 仅索引池 999 上限 |
| B4 | 帧白名单闸+每槽 1s 限流+5s 半帧期限+300s 绝对寿命踢线 | ClientSession.cs:298-345,574-600;ConnectServerHost.cs:1035-1086 | 无白名单(未知码 log+drop)、无限流、无期限 |
| B5 | CS→JS 实链:拨号+1..30s 退避+512KiB 有界队列+JS 双门+busy 日志+HWID 转发 | ConnectServerHost.JoinLink.cs:22-154;ConnectServerHost.cs:184-185,1193-1205 | 无 JS(登录在 GS;grep JoinServer 0 命中) |
| B6 | UDP 心跳面:0x01 GS 16B+0x02 JS、只收不回、10s 老化、4096B 累积器 | UdpFrameReader.cs;ConnectServerHost.cs:745-858,954-1004 | 无 UDP 面(GS 心跳走 TCP keepalive) |
| B7 | 服务器列表静态文件:ServerList.dat 六列 MemScript 词法器+2s mtime 热重载+失败保留旧表 | ServerListEntry.cs:74-376;ConnectServerHost.cs:187-272,707-731 | 列表纯动态注册,无文件 |
| B8 | 出站 0x800 门+>510 条 8B 过载帧+非空列表 8B 伴随帧 | ClientSession.cs:608-684,743-752 | 无出站上限 |
| B9 | 运维面:runtime/status.json、stop.request、后台 Supervise 重启、CLI 参数 | Program.cs;ConnectServerHost.cs:356-382,1098-1163 | 控制台 exit 循环+thread.Abort |
| B10 | 断连审计分型(干净 FIN/recv 失败/尺寸门)+DisconnectLog 开关 | ClientSession.cs:134-176;ConnectServerHost.cs:939-947 | 仅 "Client at Index N closed" 一行 |

### C. 双有但语义不同

| # | 项 | MuEmu | 主侧 | 判定 |
|---|---|---|---|---|
| C1 | 欢迎帧 | OnConnect→SConnectResult(1)→线字节 C1 04 00 01(WZConnectServer.cs:21-26) | RunAsync 首发 C1 04 00 01(ClientSession.cs:105) | **一致**(线字节同形,发送时机同为受理后即发) |
| C2 | F4 06 条目第 4 字节 | GS 注册声明 Type(PVP=0/NoPVP=1,GS 侧 CSClient.cs:63)经 ServerDto 下发 | 曾硬编码 0,现 (byte)entry.PasiveServer(ClientSession.cs;S21 原生=记录 type@53) | **差异(已登记-A-5 → 2026-11-04 落码闭合)**(MuEmu 为第三条独立谱系佐证:该字节是 GS 声明的服型,不应恒 0) |
| C3 | F4 06 计数与条目布局 | CountH/CountL 大端+条目 Index u16LE+Load+Type(S2C.cs:40-46) | u16 大端计数+code u16LE+load+0(ClientSession.cs:627-635) | 一致(除第 4 字节外逐字节同族) |
| C4 | F4 03 选服 | 无闸直回;查无键抛 KeyNotFound→断连(MainServices.cs:43;WZServer.cs:150-155) | 五重闸(存在/可见/GS 在线/JS 在线+负载≤0x400),查无静默(ClientSession.cs:686-718) | 等价替代(闸门=S21 原生;MuEmu 断连是其异常处理路径的副作用,不作判据) |
| C5 | GS 心跳传输 | TCP keepalive 10s+token(CSClient.cs:67-77) | UDP 16B 无鉴权(ConnectServerHost.cs:806-858) | 等价替代(结构同为周期上报负载;传输/鉴权=参照系) |
| C6 | 过期除名 | 30s 无心跳且 **Visible** 才清(ServerManager.cs:118-121,HIDE 服漏清=其自身怪癖) | 10s 全量老化(ConnectServerHost.cs:285-287,954-962) | 一致(常量差不判;同为"超窗→除名") |
| C7 | 空列表处置 | 回 count=0 的 C2 F4 06,不断连(MainServices.cs:26-37) | 回空列表帧,不断连(ClientSession.cs:649-671) | 一致(两侧行为同形;与 S12 的"空列表断连"形成对照) |
| C8 | 列表来源 | 纯动态(GS 注册+心跳维持) | 静态文件+心跳在线交叉 | 等价替代/参照系差异(架构级;"哪台服在列表里"的最终判定都=可见性∧在线) |
| C9 | 分帧累积 | 单 recv 内多帧循环;**跨 recv 残帧丢失**(WZServer.cs:110-134) | 跨 recv 累积+TryPeek 挂起+5s 期限(ClientSession.cs:148-161) | 等价替代(主侧=S21 原生;MuEmu 残帧丢失属其自身缺陷,不作主侧判据) |
| C10 | 头族 | C1/C2/C3/C4 全收(C3/C4 走 SimpleModulus 解码路径) | 仅 C1/C2,前缀不符 type4 硬封(ClientSession.cs:246-257) | 等价替代(S21 原生只认客户端面明文;MuEmu 宽松属参照系) |
| C11 | 并发上限 | 每服 999 会话索引(FreeIndex) | 10,000 槽+每 IP MaxIpConnection 门 | 等价替代(常量差不判;每 IP 门=主侧独有) |
| C12 | 未知码处置 | log "Invalid OpCoder" 后丢弃,连接保留(Packet.cs:304-323) | 白名单外 type3 软封+断连(ClientSession.cs:298-309) | 等价替代(主侧=S21 原生;MuEmu 宽松属参照系) |
| C13 | 会话关闭 | Disconnect+FirstOrDefault 摘表,非幂等(WZServer.cs:65-70) | TryDispose Interlocked 幂等+快照枚举(ClientSession.cs:796-821) | 等价替代 |
| C14 | 请求 code 宽度 | CServerInfo.Index=u16(Services\C2S.cs:22-24) | 单字节 id(ClientSession.cs:691) | 一致(跨代帧长/字段宽不判差;同为"按 code 查表回地址") |

## 六、结论与建议

**参照价值**
1. **A-5 第三重互证(本对比最有价值的产出)**:MuEmu 的 F4 06 条目第 4 字节=GS 注册时声明的服型 Type(PVP=0/NoPVP=1),与 S12 btPlayType、S21 原生记录 type@53 三线独立汇合——A-5(主侧曾硬编码 0)是唯一被三方共同指向的主侧真实缺口,验收边界已大部兑现(2026-11-04:ClientSession.cs 第 4 字节改写 entry.PasiveServer+换位断言落码+重写侧 wire 复跑同形;剩真客户端对拍,见总账 §二)。
2. MuEmu 是**同语言(C#)独立实现**,其 ServerManager"注册表+心跳老化+广播"与主侧"静态表+UDP 心跳+老化巡检"互为镜像,可作心跳/列表回归的第二参照系;其 SServerInfo/SServerList 契约类是 22B C1 F4 03 与 C2 F4 06 布局的可读规格书。
3. MuEmu 证明"无 JS、登录在 GS"是一条真实存在过的架构路线——反衬主侧 CS→JS 拨号+HWID 转发确为 MUDevs S21 自有设计(总账 §一),不应从任何旧季"补齐"。

**可搬运面**
1. 无需搬运代码。MuEmu 无一主侧缺失的标准协议面;其令牌注册(apiKey)、好友中继、列表主动推送仅在做"可选增强"时才有参考意义(总账 §〇 口径)。
2. 唯一值得借鉴的工程点:MuEmu 把 GS↔CS 心跳做成带鉴权的 TCP 消息——若未来要给 UDP 心跳面加源认证,除现有 HeartbeatAllowList 外,可参考其 token 校验的"校验失败只记日志不注册"的温和语义(ServerManager.cs:49-53)。

**风险面**
1. MuEmu 自身缺陷不得作为主侧判据:①跨 recv 残帧丢失(分帧);②GetServer/Keep 对缺失键抛异常→断连;③30s 老化漏清 HIDE 服;④SServerListS0 重复登记 0x06F4;⑤thread.Abort 粗暴关停。这些点主侧现实现均更严或等价,反向"对齐"没有任何理由。
2. MuEmu 的加密存货(SimpleModulus 解码路径、Rijndael)在 CS 进程内不可达——若有人以"MuEmu 支持 C3/C4"为由要求主侧放开 C3/C4 前缀门,应拒绝:S21 原生白名单只认明文 C1/C2(总账 §三 保留登记)。
3. MuEmu 44405/55980 端口硬编码、配置可交互生成,与主侧"原生 ini 键面+模板"的运维口径不同;对照部署文档时不要混用两侧键名。

---

### 执行摘要

1. 对比范围:S21 重写 13 个生产 .cs(4,322 行,台账 178 行)vs MuEmu-CS CSEmu 20 个 .cs(1,103 行)+ WebZen 底座 5 关键文件(1,596 行);判定分布:一致 20、等价替代 39、差异(已登记-A-5)1、主侧独有 111、台架 7;MuEmu 侧去向 59 项(等价替代 24/一致 5/A-5 互证 2/主侧无此面 28)。
2. 同语言、无继承:主侧全部形状锚定 S21 原生伪码,MuEmu 特有面在主侧零痕迹,反之亦然;重合形状均属 MU 协议族公共骨架。
3. 特别核查①:MuEmu 无 JoinServer(grep 0 命中,登录在 GS),CS 零出站拨号——主侧 JoinLink 拨号+93B HWID 判主侧独有,无对应物。
4. 特别核查②:MuEmu 无列表文件(XmlManagement 只管 configuration.xml);列表纯 GS 注册;**条目第 4 字节=GS 声明 Type(PVP/NoPVP)→ A-5 第三重互证**,本对比唯一已登记差异(2026-11-04 已落码闭合,见总账 §二)。
5. 特别核查③:SimpleModulus 实现完整但 CS 进程未装钥匙、Rijndael 未启用——两侧 CS 实况同为明文 C1/C2,加密功能面无差。
6. 特别核查④:MuEmu 无 HWID/AntiDDos/UDP 心跳面,如实记 MuEmu 独有方向为空;其 GS 心跳=TCP keepalive+apiKey,与主侧 UDP 心跳判等价替代。
7. 特别核查⑤:主侧 HWID 登记、JoinLink 有界队列、AntiDDos 三门在 MuEmu 完全无对应——印证其为 MUDevs S21 自有防护/链路设计,正确性只能靠原生伪码自证。
8. 差异账:A 组 8 项全部参照系差异、无缺口候选;B 组 10 项主侧独有(S21 原生);C 组 14 项中仅 C2 判差异(已登记-A-5),其余一致/等价替代。
9. 无新增"差异(新)"级缺口;MuEmu 自身缺陷(残帧丢失/键异常断连/HIDE 漏清/重复登记/Abort 关停)均不作主侧判据。
10. 建议:仅推进 A-5 施工(三线互证已闭合);其余维持总账 §三 决策边界,MuEmu 差异化功能只作可选增强备查。
