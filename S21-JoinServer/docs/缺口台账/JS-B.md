# JS-B 域：Socket 层 / IOCP / 连接生命周期 / 分帧与准入门 / 出站发送 / 抓包设施

> ★ **现值注（2026-11-06 复核）**：本表主体与行内「主侧证据」列＝**2026-10-24 实现快照**，行号不随现树维护（读法同 [JS-A.md](JS-A.md) 订正 C-8）；对拍语义（状态列）仍是原版×重写的真值判定，**不代表缺陷仍开**。机读现值唯一承载点＝[JS-B.json](JS-B.json)：登记缺陷 **8/8 全部 `verified_fixed`、0 open**，逐条证据锚见 JSON `defects[].fix_evidence`。底部「缺陷登记」D1..D8 为当时修法提案，**已全部落地收口**（D1 accept 瞬时错误重试、D2 全局连接容量门+陈槽回收、D3 非法头拒绝（`skipLeadingGarbage=false`、不收 0x38）、D4 有界出站队列+发送超时、D5 发送失败进拆链、D6 清理链对序+DelServer 四元日志、D7 下线群发 `BuildOfflineBroadcast`、D8 `_lastDisconnectUtc` 摘除）；现值由 [统一总账](../JoinServer_总览_2026-10-27.md) §二与 `GapRegressionSelfTest`/`IntegrationSelfTest`（506+387 断言，2026-11-06 复跑绿）承载。

> 主侧：`S21-JoinServer/src/`（JoinServerHost.cs / JoinProtocol.cs 仅取长度门段 / JoinCapture.cs / JoinServerOptions.cs / Program.cs）
> + 共享分帧器 `Common/Protocol/src/MuPacketStreamDecoder.cs`
> 原生真值：`S21/_s21_re/dumps/JoinServer/JoinServer_recovered.c`（20815 行 / 352 函数，`FUN_1400xxxxx`）
> 判定口径：只看职责与结构；码值/头码/偏移/常量/变量名不作差异依据。本域为「主侧 × S21 原版」双列，S12/S13 不参与。
> 原生对象布局速记（本域取证所得，供行号复验）：`CSocketManager` 全局 `PTR_PTR_1443155e0`，400 槽表
> `DAT_144308160`（步长 0x88；`+0x08` 自身索引自校验 / `+0x0c` 在用水位 / `+0x20` socket 句柄 / `+0x38` IP 串 /
> `+0x6c` u16 服务器码 / `+0x70` 最近收包 tick），监听 socket 在对象 `+8`，accept 线程 `+0x20`，
> 16 个工作线程句柄在 `+0x28..+0xa7`，完成包环形队列在 `+0xb0`（条目步长 0x2008），
> 事件句柄 `+0x4010138`，完成端口 `+0x4010140`，总锁 `+0x4010150`，对象总尺寸 0x4010178。
> 另有独立的 `CConnection` 类（尺寸 0x100030：socket `+0x10`、512KB 接收缓冲 `+0x19..0x80018`、
> 剩余长度 `+0x80018`、512KB 待发缓冲 `+0x8001c`、待发长度 `+0x10001c`、派发回调 `+0x100020`、CS `+0x100030`），
> **四条 `[Connection]` 日志全部属于这个类，不属于客户/服务器入站路径**（详见 B-08/B-12 判定）。

| # | 对照项（职责） | 原版证据 | 主侧证据 | 状态 | 缺口 | 判定理由 | 影响 |
|---|---|---|---|---|---|---|---|
| B-01 | IOCP 完成端口装配（每连接关联 + CIOC 失败支） | FUN_1400196ec @ C:18039-18075 | JoinServerHost.cs:66-71,187-204 | 一致 | — | 原生对每个 accept 到的 socket 调一次关联端口，失败即双通道记日志并 closesocket；主侧无 IOCP，`TcpListener`+每连接 async Task 完成同一职责（"每连接绑定一套完成机制、装配不成即弃 socket"）；托管层不存在对应失败模式，错误支不可达 | 无 |
| B-02 | 工作线程数与等待循环（WaitForSingleObject 错误支） | FUN_140019960 @ C:18082-18138；FUN_140018720 @ C:17742-17750 | JoinServerHost.cs:206-245 | 一致 | — | 原生 16 个 worker 等事件→弹环形队列→按 head 派发（队列条目 = u16 槽号 + head + 载荷 + 长度）；主侧按连接分配任务。线程数与等待句柄不是行为契约；原生"WaitForSingleObject 失败→worker 静默退出（永久降容量）"在主侧无对应物且属退化支 | 无 |
| B-03 | 监听 socket 创建/绑定/监听/backlog/SO_REUSEADDR/双栈 | FUN_140018720 @ C:17760-17763（仅见监听句柄关闭）；全仓 `IAT_ws2_32_bind/listen/setsockopt/WSAStartup` 0 命中 | JoinServerHost.cs:68-71；Program.cs:83-86 | 证据不足 | 缺 bind/listen/backlog/复用位调用点 | 只能证明存在一个监听 socket（对象 `+8`，关停时 closesocket）与 AF_INET 族（同类 socket(2,1,0) 于 FUN_140008880 @ C:6451）；backlog、SO_REUSEADDR、IPv4/双栈无原生行可比 | 主侧 backlog=128、`IPAddress.Any` 属合理选择，但**无法与原生核验** |
| B-04 | accept 循环与瞬时错误重试 | FUN_1400196ec @ C:17982-17993 | JoinServerHost.cs:115-141；Program.cs:123-135 | 有差 | P2 → D1 | 原生 accept 返回 -1 时：10035(WSAEWOULDBLOCK) 属正常继续，其余错误**记日志后回到循环顶继续 accept**，服务不中断；主侧仅吞 `OperationCanceledException`，任何 `SocketException` 逃逸出 `RunAsync` → 顶层 catch → Fatal 日志 + fatal status + 退出码 1 | 监听期一次瞬时 accept 失败即整服退出；原生只多打两行日志 |
| B-05 | 每连接对象槽位容量与分配/回收 | FUN_1400196ec @ C:17994-18035,18076；FUN_140017ea0 @ C:17515-17531 | JoinServerHost.cs:187-204,398-415；ServerRegistry.cs:1-108 | 有差 | P2 → D2 | 原生 400 固定槽：先扫"socket==-1 且空闲超过 10s 的最旧槽"，否则从轮转游标 `uRam00000001402f7e84` 取首个空槽，**全满则直接 closesocket 且不打日志**；主侧 `_nextConnectionId` 单调自增、`_connectionsById` 无上限，400 上限只在 head-0x00 注册时由 `TryRegister` 把关 | 未认证对端可无限建连（每条 = ServerConnection + 8KB 读缓冲 + 解码器 List），原生第 401 条被静默拒绝 |
| B-06 | 入站首帧投递（WSARecv 错误支 + 关连处置） | FUN_1400196ec @ C:18045-18065 | JoinServerHost.cs:212-224,247-279 | 一致 | — | 原生在槽初始化后立即投递首个接收，997(ERROR_IO_PENDING) 视为正常，否则日志 + closesocket + 走 DelServer 全链；主侧进入读循环即投递，读异常/`received==0` 经 catch→finally 跑完整清理链（含 RemoveByOwner / DeleteByServerCode / servers.Remove） | 无 |
| B-07 | 分帧入口最小长度门 | FUN_140008ae0 @ C:6485-6501 | MuPacketStreamDecoder.cs:58-61,90-93,100-103 | 加严 | P3（附：原版缺陷不 replicated） | 原生**没有**"至少 N 字节才判定"的前置门：长头在只到 2 字节时即读 `buf[1..2]`（陈旧字节参与长度计算，属原生越界读）；主侧 `<2` 等待、C2/C4 需 3 字节、0x38 需 10 字节 | 主侧更正确、不会据陈旧字节算长；原生该越界读明确**不复刻** |
| B-08 | C1/C2 头判定与非法头处置（`Protocol header error`） | FUN_140008ae0 @ C:6488-6500,6493-6495,6518-6523 | MuPacketStreamDecoder.cs:65-72,81-109；JoinServerHost.cs:250-253 | 有差 | P2 → D3 | 原生白名单 {C1,C3}→长度取 `buf[1]`、head=`buf[2]`；{C2,C4}→长度 `buf[1]<<8\|buf[2]`、head=`buf[3]`；**其余一律 level0 记 `Protocol header error (Header:%x)` 后 closesocket**，无其它副作用；主侧额外接纳 0x38(DEVS) 头（`headerSize=10`、4 字节小端长度），并在首个字节非法时用 `FindIndex` **跳过所有前导垃圾**直到出现合法头 | 原生立即断连的畸形字节流在主侧被吸收续读；0x38 帧主侧可解析而原生按非法头关闭。日志文本与原生的 Header 字段也丢失 |
| B-09 | 帧长下界门（`Protocol size error` 之小的一侧） | FUN_140008ae0 @ C:6501,6516-6517 | MuPacketStreamDecoder.cs:111-119 | 加严 | P3 | 原生阈值恒为 **3**（长短头同阈值，`uVar4 < 3` → `Protocol size error (Header,Size,Head)` + 关）；主侧用 `packetSize < headerSize`，即 C1/C3=3、C2/C4=**4**、0x38=**10** | 声明长度 3 的 C2/C4 帧原生会照常派发、主侧拒并断连（现网未见此类帧，故仅 P3） |
| B-10 | 帧长上界门（入站超长） | FUN_140008ae0 @ C:6502-6507；`Max msg size Type 1/2` 实属出站：FUN_140008be0 @ C:6559,6590 | MuPacketStreamDecoder.cs:13,111-119；JoinServerHost.cs:1599 | 加严 | P2 | 原生入站解析**没有上界门**，只有 512KB 接收缓冲的物理约束（长度不足时 `param_1 < uVar4` 转等待并按需重投 WSARecv）；主侧默认 `maximumPacketSize=0x2400`，声明长 >9216 即抛 + 断连 | 合法长帧（C2 头可声明至 0xFFFF，如公告/状态大块）在主侧被拒并断连；GS 现用帧均 <130 字节，故不阻断当前链路 |
| B-11 | 长度字段字节序与 head 取位 | FUN_140008ae0 @ C:6489-6499 | MuPacketStreamDecoder.cs:86,96；MuPacketFrame.cs:1-32 | 一致 | — | 长短头均大端 2 字节、head 在头后第 1 字节（短头 buf[2]、长头 buf[3]），主侧逐条件同构；`headerSize-1` 取 head 与原生偏移等价（码值不同不算差异） | 无 |
| B-12 | 门序倒置审查：非 C1/C2 头 + 坏尺寸组合是否漏硬封（CS B-11 同形预设） | FUN_140008ae0 @ C:6488-6501,6518-6523 | MuPacketStreamDecoder.cs:81-119；JoinServerHost.cs:375-377,250-257 | 一致 | — | **本域独立核定：CS 那条 P1 不迁移。** JS 原生只有两道门且两路处置**完全相同**（level0 日志 + closesocket，无 `enabledType`/硬封/黑名单概念——JS 侧不存在 CS 的 AntiDDos 梯子）；主侧 switch 先判头（`default:` 抛）、后判长，两路也都只落到"记日志 + 关连接"。C3/C4 在 JS 原生属**合法头**（与 CS 只认 C1/C2 不同），故"坏尺寸 C3 漏硬封"在 JS 无从成立 | 推翻任务简报的"该缺陷在 JS 同样成立"预设；无需修复 |
| B-13 | 出站单帧大小入口门 | FUN_140018b50 @ C:17795-17797 | JoinServerHost.cs:1610-1628 | 有差 | P3 | 原生入口四门之一为 `param_4 < 0x2001`：>8192 字节的出站请求**静默 return 0，无日志、无关连、无排队**；主侧无任何尺寸门，任意长度直排 `WriteAsync` | 主侧比原生宽松（会真发出 >8KB 帧），调用方能拿到失败/成功信号而原生给的是无声失败；语义分叉不阻断 |
| B-14 | 出站待发队列上限与超限拆链 | FUN_140018b50 @ C:17832-17857；FUN_140008be0 @ C:6543-6594 | JoinServerHost.cs:1610-1628,1321-1340 | 缺失 | P1 → D4 | 原生两套出站都有**有界队列 + 超限即拆**：槽位路径 128KB（`+0x2203c` 计数，`0x20000 < len+size` → closesocket + DelServer(line 393)）；CConnection 路径 512KB（`iVar5+param_3 < 0x80001` → `Max msg size (Type: 1)` + 关）。主侧只有 `SemaphoreSlim(1,1)` 串行化，等待者个数即队列长度，**无上限、无超时、不拆链** | 对端不收时主侧无界堆积并让该连接的读循环无限 await（其账号/槽位一并冻住）；原生 128KB 即断连并跑完断连副作用 |
| B-15 | 非阻塞/挂起错误码容忍（WSAEWOULDBLOCK 10035 / ERROR_IO_PENDING 997） | FUN_140018b50 @ C:17810-17830；FUN_140019020 @ C:17929-17933；FUN_140008be0 @ C:6555-6563 | JoinServerHost.cs:1612-1617 | 一致 | — | 原生槽位路径把 997 当"已受理"，CConnection 路径把 10035 转成入队；主侧托管 await 天然不存在这两个码，等价于"受理即成功" | 无 |
| B-16 | 部分发送续发与待发队列出队分片 | FUN_140019020 @ C:17893-17928 | JoinServerHost.cs:1616-1617 | 一致 | — | 原生按完成字节推进游标，未发完继续 `send()` 循环（CConnection @ C:6553-6582）；有排队数据时按 **0x2000（8KB）** 一片重新提交。主侧 `WriteAsync` 内部循环至写完且串行锁保序。分片粒度不是契约 | 无 |
| B-17 | 发送失败是否关闭连接 | FUN_140018b50 @ C:17810-17828；FUN_140019020 @ C:17932-17948；FUN_140008be0 @ C:6568-6577 | JoinServerHost.cs:1335-1338,250-279,1424-1441 | 有差 | P1 → D5 | 原生所有发送失败（非 997）一律：日志 → `closesocket` → **DelServer 全链**（账号清扫 + WZ_DISCONNECT_MEMB + 下线群发）。主侧只有"帧处理器内的应答发送"会因异常逃逸到读循环 catch 而拆链；`SendToAllAsync` 与 `CleanupSessionAsync` 的 owner 通知都**catch 后仅 warn，不 Dispose、不清槽** | 群发/清理路径的失败会把连接留在 `_connectionsById` 里当"僵尸槽"：不释放账号、不再跑断连副作用，且每轮广播都对它重试 |
| B-18 | closesocket 错误支 / socket 句柄生命周期 / 半关闭 | FUN_1400196ec @ C:18056-18064,18076；FUN_140018720 @ C:17760-17763；FUN_140008a10 @ C:6458-6468 | JoinServerHost.cs:146-149,277,1565-1568 | 一致 | — | 原生关 socket 后把槽句柄写成 -1（幂等门 `!= -1`），`closesocket` 失败时把 WSAENOTSOCK(0x2736) 当"已关"吞掉、其它码才记日志；全仓无 `shutdown()` ⇒ 不存在半关闭语义。主侧 `TcpClient.Dispose()` 同样幂等、同样双向立即销毁 | 无 |
| B-19 | 出站派发目标（定向 / 群发 / 排除自身） | FUN_14000a890 @ C:7414-7457；FUN_140017ea0 @ C:17598-17608 | JoinServerHost.cs:1321-1340,426-439,452 | 一致 | — | 原生群发就是"扫 400 槽 + 逐槽四门校验 + 排除 param_1 自身"，主侧 `SendToAllAsync(packet, exceptSlot)` 同构；每槽发送前重验"索引自校验/在用/socket!=-1"，主侧重验连接在字典中且已 Dispose 时抛异常被 catch | 无；子条件"排除 `DAT_1443081ca[i]==DAT_1402f7e60` 的槽"含义未见写点，记入 §剩余 |
| B-20 | 抓包记录字段 | FUN_14000a890 @ C:7090-7096 | JoinCapture.cs:169-204,249-291,309-340 | 有差 | P3（附：原版串残缺=原版缺陷） | 原生每包只记 `Head` 与 `size`（格式串 `[RecordPacket] Head:%X, size:%d, sIndex:%` 第三个 `%` 后**没有转换符**，槽索引实际未打印），不记方向、不记 IP、不记原始字节；主侧记 connId/endpoint/方向/头类/声明长/实际长/head/RawHex/全局序号/连接内序号/UTC | A/B 对拍不能按字段一一对齐；主侧为超集，无功能缺口 |
| B-21 | 抓包开关来源 | FUN_14000a890 @ C:7091（`DAT_1402f7e64 != 0`）；全仓该全局**无写点**、无 ini 键行 | JoinServerOptions.cs:83,85,147-148；Program.cs:93-101；JoinServerHost.cs:55-61 | 证据不足 | 缺原生开关写入链 | 只能证明原生存在一个进程级布尔门；其来源（ini / 调试常量 / 命令行）0 行，无法判定默认态。主侧 `RecordPackets` 默认 false、`CaptureOutputPath` 默认 `runtime/join-capture.json`，并有 `--record-packets`/`--capture-output` 覆盖 | 若原生该位常态为 0 则两侧默认一致；无法坐实 |
| B-22 | 抓包落盘时机与体积增长 | FUN_140019bf0 @ C:18177-18230（逐行追加式文件日志器） | JoinCapture.cs:275-291,293-307 | 有差 | P3 | 原生按行追加、单条成本恒定；主侧每记一条就把**整个文档**序列化写 `.tmp` 再 `Move` 覆盖 ⇒ O(n²) | 长会话/高包频时抓包开启会拖慢读循环（同一连接上的 await 路径），极端时放大 B-14 的堆积 |
| B-23 | 断连清理链：触发点与副作用顺序 | FUN_140017ea0 @ C:17469-17626（顺序：DelServer 日志 → 复位槽（含 `+0x70`=GetTickCount）→ 遍历在线表按 u16 服务器码匹配 → 逐条 `[AccountInfo] Account disconnected by clear` + `EXEC WZ_DISCONNECT_MEMB` + CloseCursor/FreeStmt + 哈希摘除 → FUN_140006480(code) → 群发下线帧）；账号表另一路摘除见 FUN_14000a0a0 @ C:6696-6880 | JoinServerHost.cs:258-279,1368-1452（顺序：RemoveByOwner → CleanupSessions（HWID Delete → DisconnectMemberAsync → 通知属主）→ DeleteByServerCode → servers.Remove → DelServer 日志 → Dispose） | 有差 | P2 → D6 | 触发时机等价（都在 socket 拆除的那一刻、同一函数内跑完）；但**顺序倒置**：原生先复位槽（此后新连接立即可复用该 400 槽之一）再扫账号，主侧先跑完全部副作用、最后才 `Remove`+写 DelServer 日志；主侧的 DelServer 日志也不带原生的 (index)(name)(ip,port) 四元字段 | 断开洪峰时主侧清理窗口更宽（槽在整链跑完前仍占位）；日志字段不足以与原生逐行对账 |
| B-24 | 断连清理链：服务器槽位下线的全局群发 | FUN_140017ea0 @ C:17598-17608（构造 6 字节帧后对 400 槽逐个 DataSend，排除类型等于 `DAT_1402f7e60` 的槽） | JoinServerHost.cs:258-279（无）；JoinProtocol.cs 全部 `Build*` 里无对应组帧器 | 未复刻 | P1 → D7 | 原生在服务器槽位被摘除的**这一刻**无条件向所有其它槽群发一条下线通知；主侧的 finally 链只做本进程内字典/账号清理，`SendToAllAsync` 从不在断连路径上被调用，也没有该帧的构造代码 | GS/其它属主服不会被告知该服务器已下线 ⇒ 互联表残留死条目、玩家可能被判重复在线；帧内字段属 C 域，但"是否在这一刻发出"是本域缺口 |
| B-25 | 限速 / 防洪职责是否存在 | FUN_1400196ec @ C:17982-18079（accept 线程只有 400 槽门 + 条件回调）；FUN_14000a890 @ C:7090-7092（只刷 `+0x70` tick） | JoinServerOptions.cs:110-121,154；JoinServerHost.cs:1232-1236,1268 | 一致 | — | JS 原生**不存在** CS 那种 AntiDDos 梯子 / per-IP 并发闸 / 1s 限速：整个 accept 簇与派发簇没有 IP 计数、没有秒级窗；唯一的"限制"是硬 400 槽。主侧也没有 per-IP 计数，只有可选的 head-0x03 同连接限速（默认 0=关，且其原生依据表未复原） | 不硬造"未复刻"；两侧在 socket 层同样不设防洪 |
| B-26 | accept 前准入门（WSAAccept 条件回调） | FUN_1400196ec @ C:17983-17985（第 4 参 `UNK_140019260`）——**该回调体 0 行** | JoinServerHost.cs:127-137；AllowConnectionManager.cs（IP 名单）+ JoinServerOptions.cs:17,19,136 | 证据不足 | 缺 `UNK_140019260` 函数体 | 原生确实把一个条件回调交给 WSAAccept（可在建连前拒绝），但回调判什么（IP 名单？槽位？MAC?）无法静态判定；主侧在 `AcceptTcpClientAsync` 返回后、创建会话前用 `AllowableIpList` 拒绝并 Dispose | 主侧"先建 TcpClient 再拒"与"回调内拒绝"相比多占一次临时句柄，属 P3 级实现差；不能据原生定罪 |
| B-27 | 接收缓冲累积上限 / 溢出保护 | FUN_140008ae0 @ C:6509-6514（剩余长度就地压缩，物理上限 512KB）；FUN_140019960 @ C:18119-18127（每条目 0x2008） | MuPacketStreamDecoder.cs:41-53；JoinServerHost.cs:212 | 加严 | P3 | 原生：解析器就地压缩、无"累积多少字节即断连"的显式门（最坏 512KB）；主侧 `Append` 超过 `2*0x2400`（18432 字节）抛 InvalidDataException ⇒ 关连 | 主侧更早拆慢速/碎片化对端（正向），但一个合法但被网络切碎的 >18KB 单帧会误断（与 B-10 同因） |
| B-28 | UDP 侧 socket 装配与 sendto 失败支 | 全仓 `IAT_ws2_32_sendto/bind` 0 命中；UDP 栈 0 行（心跳周期证据仅在别处） | JoinServerHost.cs:73,1453-1499,1501-1523 | 证据不足 | 缺原生 UDP socket 创建/bind/sendto 调用点 | 无法判定原生 UDP 走的是同一 SocketManager 对象还是独立 socket，也无法比对 sendto 失败后的处置；主侧独立 `UdpClient` + 失败仅 warn + 记捕获 | 不影响 TCP 面结论；UDP 心跳语义属 D 域 |
| B-29 | 多线程发送的并发保护 | FUN_140018b50 @ C:17794,17818-17860；FUN_140008be0 @ C:6541,6549 | JoinServerHost.cs:1577,1612-1628 | 一致 | — | 原生两条出站路径全程在 per-connection 临界区内做"检查槽位→改队列→提交"，失败支还会**重新进入 CS 再校验四门**才关连；主侧 `_sendLock` 同样把"取流→写完→捕获记账"串行化，异常必在锁内抛出后 Release | 无 |
| B-30 | 启动期 socket 初始化失败时的进程行为 | 无行（WSAStartup / 监听建立 / 线程创建 0 行） | Program.cs:123-135,68-76；JoinServerHost.cs:66-71 | 证据不足 | 缺原生启动失败支 | 原生只有对象析构链（FUN_140018720 @ C:17723-17765）证明关停动作；初始化不成时是弹框、退出还是重试无从判定。主侧绑定失败 → Fatal 日志 + `runtime/fatal` 状态 + 退出码 1（fail-fast） | 主侧行为自洽，无原生对照可判对错 |
| B-31 | 连接槽位/计数字典在失败路径的回滚完整性（CS B-27 同形审查） | FUN_1400196ec @ C:18019-18035,18076（无空槽即关，**此时尚未创建任何账号/HWID 记录**）；FUN_14000a0a0 @ C:6696-6880（账号摘除即释放哈希节点） | JoinServerHost.cs:127-137,187-204,398-415；`_lastDisconnectUtc` JoinServerHost.cs:28,639-643 | 有差 | P3 → D8 | **CS 的 `_ipCounts` 不回滚缺陷在 JS 不成立**：JS 主侧没有 per-IP 计数字典，accept 后拒绝与注册满都只做 `Dispose`，无计数需要回滚；注册满路径虽靠"Dispose → 读循环异常 → finally"间接回收，但链完整。残留唯一泄漏点是 `_lastDisconnectUtc` 只增不删（原生把该时间戳存在账号状态 blob 内、随记录摘除自然消失） | 长跑进程的断开限速记忆表随账号数单调增长（每条约 40 字节），不改变行为、只吃内存 |
| B-32 | FIN / 半关闭与读结束处置 | FUN_1400196ec @ C:18056-18064（唯一的关闭路径为 closesocket，全仓无 shutdown） | JoinServerHost.cs:219-222,277 | 一致 | — | 原生收 0 字节即关（无优雅半写、无 linger）；主侧 `received==0` 直接 `return` → finally Dispose 同语义 | 无 |
| B-33 | head 白名单在门序中的位置与"帧已消费"语义 | FUN_14000a890 @ C:7097-7101（分帧完成后才按 head 分派）；@ C:7460-7463（head 越界只记 `TEST %X`） | JoinServerHost.cs:322-378 | 一致 | — | 两侧都是"先成帧、后按 head 分派、越界 head 只记日志且**帧被消费、连接保留**"；主侧 default 打 `[Protocol] unsupported head`。head 集合本身（0x00..0x50 的语义）归 C 域 | 无 |
| B-34 | 分帧层与语义层的头类耦合（各 head 处理器的再校验） | FUN_14000a890 @ C:6488-6501 与 @ C:7097（head 分派与 C1/C2/C3/C4 头类无关） | JoinProtocol.cs:135,183,214,313,373,540,628,689,714 | 加严 | P3 | 原生各 case 直接从 `param_3+offset` 取值，不再看头类；主侧每个 `TryParse*` 都硬要求 `packet[0]==0xC1`（部分还要求 `packet[1]==期望尺寸`）⇒ 同一 head 若由 C2/C3/C4 承载，主侧判 malformed | 若真实 GS 用长头承载这些请求则主侧不可达（需 C 域抓包核定）；本域只登记结构分叉 |

**计数**：34 条 ｜ 一致 13 / 有差 9 / 加严 5 / 缺失 1 / 未复刻 1 / 证据不足 5 ｜ 缺口分级：P1×3、P2×5、P3×8、原版缺陷注×2（B-07 越界读、B-20 格式串残缺）、证据缺口×5。

## 缺陷登记

### D7 · 服务器槽位下线群发整体缺失（B-24 · 未复刻 · **P1**）
- **主侧**：`JoinServerHost.cs:258-279`（断连 finally 链）与 `JoinProtocol.cs` 全部 `Build*` 组帧器中都不存在原生 `FUN_140017ea0 @ C:17598-17608` 那条"摘槽后对 400 槽群发下线帧"的链；`SendToAllAsync` 只被注册（`:437`）、0x50 转发（`:452`）、0x20 用户数（`:926`）调用，**从不在断连路径上调用**。
- **触发条件**：任一 GameServer/属主服 TCP 链路断开（正常 FIN、崩溃、网络断、发送失败皆可）。
- **修法**：在 `finally` 内、`_servers.Remove(connection.Id)` **之前**（对齐原生"取码→复位→群发"次序）取 `closing.ServerCode`，用新组帧器发出原生那条 6 字节下线帧，经 `SendToAllAsync(packet, exceptSlot: connection.Id)` 发出；群发失败要按 B-17/D5 一并处理。
- **验证方式**：IntegrationSelfTest 加一条两 GS 互联用例：GS-A、GS-B 各注册 → 断 GS-B → 断言 GS-A 收到且仅收到一条原生同长下线帧，且 `_connectionsById` 不含 B；再以真机 A/B 抓包对齐 `FUN_140017ea0` 触发的 6 字节帧（head 值由 C 域定案）。

### D4 · 出站无排队上限、无超时、超限不拆链（B-14 · 缺失 · **P1**）
- **主侧**：`JoinServerHost.cs:1610-1628` 只有 `SemaphoreSlim(1,1)`；等待者个数即队列长度且无上限，`WriteAsync` 无超时。原生 `FUN_140018b50 @ C:17832-17857` 有 128KB 队列且越界即 `closesocket` + DelServer；`FUN_140008be0 @ C:6543-6594` 有 512KB 队列 + `Max msg size (Type: 1)` + 关。
- **触发条件**：对端（GS 或客户端）停止读而 JS 持续写（例如 GS 卡顿期间 0x20/0x5D 广播与逐账号应答）。
- **后果**：该连接读循环被同一个 await 冻住（`HandleFrameAsync` 内 await 应答）⇒ 连接/账号/槽位永久滞留，且 `CleanupLoopAsync` 只清"移动旗标超 30s"的记录，不会救回。
- **修法**：`ServerConnection` 增加（a）并发等待者上限（对齐 128KB：累计待写字节 > 0x20000）与（b）`SendAsync` 超时；任一越界 → 抛专用异常，由调用方按 D5 统一走"关连接 + 跑断连链"。
- **验证方式**：单测：连接到一个只 accept 不 read 的 socket，连发直到越界，断言异常类型、连接被 Dispose、`_connectionsById` 与 `_servers` 中该槽消失、断连链副作用计数与原生同形。

### D5 · 发送失败不拆链、不跑断连副作用（B-17 · 有差 · **P1**）
- **主侧**：`SendToAllAsync` `JoinServerHost.cs:1335-1338` catch 后仅 `_log.Warn`；`CleanupSessionAsync` 的属主通知 `:1437-1441` 同样只记日志。原生三处失败支（`:17810-17828`、`17932-17948`、`6568-6577`）全部 `closesocket` + DelServer。
- **触发条件**：向已被对端半关/已死但本地尚未察觉的 socket 发送（群发、下线通知、账号通知均可能命中）。
- **后果**：僵尸槽留在 `_connectionsById`，后续每次广播继续失败；账号与 HWID 名额不释放（原生此刻已扫完）。
- **修法**：在 `ServerConnection.SendAsync` 失败时置 `IsFaulted`，`SendToAllAsync` 对故障连接 `Dispose` 并从字典摘除（或让异常上抛、由持有连接的读循环 catch 统一走 finally 清理），保证"发送失败 = 断连 = 跑完整断连链"。
- **验证方式**：单测构造"发送必抛 SocketException"的连接，调 `SendToAllAsync`，断言该 id 已从 `_connectionsById`/`_servers` 消失且 `DeleteByServerCode`、`DisconnectMemberAsync` 各被调用一次。

### D1 · 监听期瞬时 accept 失败导致整服退出（B-04 · 有差 · P2）
- **主侧**：`JoinServerHost.cs:115-141` 只 catch `OperationCanceledException`；`SocketException` 逃逸至 `Program.cs:130-135` ⇒ Fatal 日志 + 退出码 1。**原生**：`FUN_1400196ec @ C:17982-17993` 除 WSAEWOULDBLOCK 外一律"双通道记日志后 continue"。
- **修法**：accept 处补 `catch (SocketException)` → 记 `[SocketManager] WSAAccept() failed with error: %d` 同形日志 + 短退避 continue（保留取消支 break）。
- **验证方式**：`--port` 起服后用 testhost 制造 accept 错误（或对监听 socket 调 `Linger`/关闭重开），断言进程仍存活且日志出现该行；正常关停路径仍退出 0。

### D2 · 缺全局连接容量门（400 槽门只在注册时生效）（B-05 · 有差 · P2）
- **主侧**：`:187-204` 无上限建会话；`:398-415` 的 400 上限要等 head-0x00 帧到达才生效（且此前已发出应答、已分配 8KB 缓冲与解码器）。**原生**：`:17994-18035/18076` 在建对象**之前**用 400 槽硬门拒绝，无空槽即 closesocket（无日志）。
- **修法**：`TrackClient` 入口加与 `_servers.Capacity` 同源的门（`_connectionsById.Count >= capacity` → `Dispose` + 计数日志），并把注册路径的 `TryRegister` 失败支保持现状。
- **验证方式**：压测脚本开 401 条连接不断开，断言第 401 条被立即关闭、`_connectionsById.Count<=400`、`runtime/status.json` 的 `connections` 不越界。

### D3 · 非法头/前导垃圾处置与原生分叉（B-08 · 有差 · P2）
- **主侧**：`MuPacketStreamDecoder.cs:65-72`（`skipLeadingGarbage` 用 `FindIndex` 跳过非头字节）+ `:98-106`（额外接纳 0x38 DEVS 头）+ `:107-108`（只有整段无合法头才抛）。**原生**：`FUN_140008ae0 @ C:6492-6496` 首字节不属于 {C1,C2,C3,C4} 立即 `Protocol header error` + closesocket。
- **修法**：JS 侧构造 decoder 时关闭 `skipLeadingGarbage`、把 0x38 从 JS 入站白名单剔除（或为 JS 单独给一个"严格模式"参数），并在 `JoinServerHost.cs:250-253` 按头非法/长非法分别落原生两条同形日志（decoder 已暴露 `LastRejectedHeader/Size/Head/TooLarge`，此前未被使用）。
- **验证方式**：单测喂 `[0x00 0xC1 0x03 0x00]` 与 `[0x38 …]` 两组流，断言主侧现在会像原生一样立即断连并打印 `[Connection] Protocol header error (Header: 0)`。

### D6 · 断连清理链顺序倒置 + DelServer 日志字段缺失（B-23 · 有差 · P2）
- **主侧**：`JoinServerHost.cs:258-279` 把 `_servers.Remove` 与 `[ServerManager][id] DelServer` 日志放在整条副作用**之后**；原生 `FUN_140017ea0 @ C:17505`（日志最先，且带 `(index)(name)(ip,port)` 四字段，`17515-17531` 复位槽）→ `17532-17595` 账号扫描。
- **修法**：把 `_servers.FindBySlot` + DelServer 日志（补齐 name/ip/port 四字段）+ `_servers.Remove` 提到 `CleanupSessionsAsync` 之前；`DeleteByServerCode`（对应原生 `FUN_140006480`）保持在账号扫描之后，与原生次序一致。
- **验证方式**：IntegrationSelfTest 用事件探针记录调用序，断言序列为 `DelServer日志 → 槽移除 → [AccountInfo] disconnected → WZ_DISCONNECT_MEMB → HWID/DELS → 下线群发`；对日志逐行与原生 `DelServer (%s) (%s,%d)` 做字段数比对。

### D8 · `_lastDisconnectUtc` 只增不删（B-31 · 有差 · P3）
- **主侧**：`JoinServerHost.cs:28,639-643` 只写不删，无过期回收；原生把该时间戳存在账号状态 blob 内（`FUN_14000a0a0 @ C:6696-6880` 摘除节点即释放）。
- **修法**：`CleanupSessionAsync` 摘除账号记录时 `TryRemove` 对应键，或给该字典加与 `DisconnectRateLimitMs` 同量级的滑动过期。
- **验证方式**：单测跑 1 万次 login/disconnect 换账号，断言字典 Count 不随账号总量线性增长。

## 对既有文档的订正

1. **不可引用 2026-09-16 三份现状总账的 socket 层结论**（`S21-JoinServer\docs\JoinServer_现状总账_2026-09-16.md`）：当前 `src/` 已重写，本轮在 `JoinServerHost.cs:66-280`（监听/accept/会话/清理）与 `MuPacketStreamDecoder.cs` 上重新取证；旧文档中凡"发送失败即断连""按 400 槽容量拒绝"一类说法与现码不符（现码 `:1335-1338` 只 warn），核对不上 ⇒ 见 D2/D5。
2. **`JoinServerOptions.cs:25-34` 关于 `MaxServers` 的注释需要收窄**：注释称"原生 ServerManager 固定 400、GetFreeServerIndex 返回 -1 时关闭入站 socket，`ServerRegistry.TryRegister` 在此执行同一限制"。S21 原生确证 400 槽门位于 **accept 线程建对象之前**（`FUN_1400196ec @ C:17994-18035/18076`），不是"注册时"；`TryRegister` 只是主侧自造的近似，且它守的是注册表而非连接表 ⇒ D2。
3. **`JoinServerOptions.cs:110-121` 把 head-0x03 限速描述为"原生 `1000 * algn_1402F7E68[4*req[53]]` 每等级表"**：本域复核 Socket 簇（accept 线程 + 派发器）**不含任何限速**，该表若存在也只可能在 C 域 head-0x03 处理器内；注释的诚实性（"0 不代表原版不限"）保留，但"原生派生于该表"的证据行号未在本域得到任何印证 ⇒ 应由 C 域补证或降级为推测。
4. **`MuPacketStreamDecoder.cs:63-72` 注释"原版协议含零填充"**：JS 原生 `FUN_140008ae0 @ C:6492-6496` 明确"首字节非法即报 header error 并关"，**不存在跳过零填充**的行为 ⇒ 该注释至少对 JS 是错的（D3）。
5. **姊妹报告 16-ConnectServer 的 B-11「门序倒置 ⇒ 漏 type 4 硬封」结论不可类推到 JS**：JS 原生白名单含 C3/C4（`@ C:6488-6500`）且非法头处置只是"日志 + closesocket"，无 `enabledType` 概念 ⇒ 本域 B-12 判 `一致`、不登记缺陷。
6. **"JS 也有 CS 式 per-IP 计数/防洪"这一预设不成立**：本域逐函数检查 accept 线程与派发器，无任何 IP 计数或秒级窗（B-25 判 `一致`），CS E 域 AntiDDos 梯子家族在 JS 侧整体不存在，不是缺口。

## 剩余证据缺口

1. **入站分帧的真正现场缺失**：`FUN_140019960 @ C:18082-18138` 是队列**消费者**，它拿到的已是"槽号 + head + 载荷 + 长度"切片（`@ C:18119-18125`，条目步长 0x2008、长度字段在 +0x2004）；**生产者（GetQueuedCompletionStatus 循环 + 客户/GS 侧的 C1/C2 分帧与准入门）在 dump 中 0 行**（无 `0x2008` 写入点、无 `GetQueuedCompletionStatus` 符号）。⇒ 结论 B-07..B-12 的分帧门序取自 `CConnection` 类（`FUN_140008ae0`），其与入站路径是否同一套门**未坐实**；需抽取 0x140019260..0x1400196ec 之间的未归属字节块与该生产者。
2. **监听装配 0 行**：`WSAStartup` / `socket(AF_INET,SOCK_STREAM)` 建监听 / `bind` / `listen` / `setsockopt` / `CreateThread` 数量全部缺失（全仓 `IAT_ws2_32_*` 枚举仅见 socket、closesocket、send、WSAGetLastError、inet_ntoa + 三个导入 thunk）。⇒ B-03/B-30 无法判。
3. **`UNK_140019260`（WSAAccept 条件回调）无函数体** ⇒ B-26 准入门内容不可判。
4. **`DAT_1402f7e64`（RecordPacket 门）与 `DAT_1402f7e60`（DelServer 群发的槽类型排除位）、`uRam00000001402f7e84`（轮转游标）均无写点** ⇒ B-19 的排除条件与 B-21 的开关来源不可判。
5. **`CConnection` 类（0x100030，四条 `[Connection]` 日志的宿主）的连接建立与归属未知**：其 ctor `FUN_140008880 @ C:6443-6455` 自建 `socket(2,1,0)` 并存派发回调，但全仓无 `connect()`；消息分发 `FUN_14001bdce @ C:18892-18910`（wParam 1/2/0x20 → `func_0x140008a50`/`func_0x140008da0`/关闭）指向的两个 0 行函数应为 WSAAsyncSelect 的 FD_* 处理。⇒ **无法判定 JS 是否存在一条出站 TCP 链路**（CS 的 A-14 同形风险）；若存在则本域 B-07..B-17 对该链路仍缺"拨号/重拨/失败码支"证据。需补 `0x140008a50`、`0x140008da0` 与 `FUN_14001bb00`。
6. **UDP 栈 0 行**（无 `sendto`/`recvfrom`/`WSAAsyncSelect`） ⇒ B-28 的原生 UDP 装配与失败处置不可判。
