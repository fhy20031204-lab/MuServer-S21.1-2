# ConnectServer 协议与原生取证

整理：2026-10-30。保留收发布局、原生函数地址、行为判据和复现实验位置；逐轮施工、过期对比及重复进度已移除。当前实现、缺口、部署和测试入口统一见[现状与功能对照](ConnectServer_现状与功能对照.md)。

## 一、取证材料与边界

| 材料 | 用途 |
|---|---|
| `ida_pseudo/ConnectServer_pseudo/shard_000.json` 等 10 分片 | 原生离线伪码；按函数地址定位，部分调用因脱壳或 VM 不完整 |
| `.ida-mcp/_cs/*.c` | 定向抽取的原生函数底稿 |
| `S21/_s21_re/dumps/ConnectServer/ConnectServer_recovered.c` | 恢复 C；与 IDA 命名不同，用地址交叉核对 |
| `.probe_cs/verify_*.py` 与对应输出、`_e13_results.json` | 原版进程抓帧、门组合、恢复与 E-13 归键实验 |
| `build/cs-audit-20261029-refresh/` | 历史重写回归、生产方法探针与原生梯子节选 |

历史实验中，脱壳镜像快速异常退出不代表原版壳程序不能运行。原版 `.probe_cs/ConnectServer.exe` 已做过活体实验；既有环境用 1234 授权应答、55970 假 JS 与 UDP 心跳配合，配置和步骤见 [取证/CS-授权链取证.md](取证/CS-授权链取证.md)(2026-11-04 迁入)及 `.probe_cs/` 工装。镜像另有 1235 字面量，关系未证。静态推导、原生活体和重写测试须分别标记。

## 二、通道与状态

- 客户端：TCP 44405，明文 C1/C2；HWID 字段和 A8 各自做局部 XOR。
- GS/JS→CS：UDP 55557，心跳入口，只收不回。
- CS→JS：`CConnection` 主动 TCP 链；原生 `::s` 句柄参与列表/选服门，成功 HWID 登记触发 93 B 上报。**`50` 身份方向全链已钉死（2026-10-31，N4-A-01 闭项）**：CS 只在首报（记录 type0 且 HWID 空，`sub_140001CB0`）发 `C1 5D 50`，之后 type=1 不再重发（CS↔JS 断链重连也不重发，map 不衰减）；JS 案 0x50（`FUN_140008120`）存进 CS 连接对象（+0x40 IP / +0x60 74B）；GS 向 JS 注册时按 IP 去重回放（JS 归档 §四 一手实测）；GS 案 80 入 map 无读者（`JoinServerLinkProtocol.cs` 原生对拍）——重写两侧同形。
- 原生 `WSAAsyncSelect(...,35)` 的掩码是 `FD_READ|FD_WRITE|FD_CLOSE`，**不含 FD_CONNECT**；句柄有效不等于握手完成。当前重写使用已连接状态，半开窗口属于已登记差异。
- GS 与 JS 各有独立 10 秒心跳计时。原生重连样本约 4–5 秒恢复；精确timer周期与半开窗口未定；原生每拍重拨无退避，重写使用有界退避。不能用恢复时延代替周期。

## 三、客户端 TCP

accept 欢迎帧为 `C1 04 00 01`。分发函数 `sub_1400047C0`；白名单为 `01 FF`、`05`、`F4 06`、`F4 03`、`FE 00`。

原生接收链区分包头、声明尺寸、白名单与包速率错误：非 C1/C2 包头、无效 HWID 等可写 type 4；非法 head/sub 或速率超限写 type 3 并断开当前连接；声明帧长越界记 `[1]/[2] Protocol size error`、断线而不写封禁。客户端尺寸门为 3..2048；异常 C2 声明 3 的原生行为涉及未初始化字节，重写保留确定性安全处理。

原生计时器 `'f'` 对应约 5 分钟连接寿命，不能描述为空闲超时。重写另有 5 秒组帧期限，是工程加严。

### HWID：`01 FF`

74 B 字段按 `{FD,48,FF}` 循环 XOR，按 NUL 结束后匹配 `^[0-9A-F]{8}(-[0-9A-F]{8}){7}$`。`sub_140005110` 为 std::regex 路径，不能当作自定义摘要算法。

成功登记函数 `sub_140001CB0`：IP 记录存在、type 为 0 且 HWID 空才写首个 HWID 并转 type 1。对应出站帧：`C1 5D 50` + IP[16]@3 + HWID[74]@19，总长 93 B。原生节点 `+0x68` 为HWID字符串size，`+0x80==0 && +0x68==0` 表示type0且尚未登记。**尾 3B 已闭（2026-10-31 全链核对）**：CS 侧 regex 只匹配 NUL 前缀；JS 案 0x50 对 74B 是**原样拷贝**（`FUN_140008120` → 连接对象 +0x60，无解析）；GS 案 80 收回放后按 IP 入 map **无读者** ⇒ 尾部字节在原生全链无任何消费者，重写零填充对所有消费者行为等价，真实客户端填什么不再影响正确性。

### 版本：`05`

`sub_140004B90` 仅在 `raw[1]==6` 形状内比较 `raw[3..5]`，相符回 `C1 04 02 01`，不符回 A8；其他形状静默。

E-13：`dword_14062B994` 对应 `[ConnectServerInfo] LauncherWEBZEN_enabledFristConnection`，严格 `==1`、缺省 0；`.probe_cs/_e13_results.json` 五轮矩阵确认，LauncherSwitch 无关。开关启用时，6 B 形状在版本比较**之前**调用 `sub_140001B10`，只把已有记录改为 type 2，未找到不建账；不以版本匹配为前提。

A8 总长 168 B，头为 `C1 A8 05 v1 v2 v3`：

| 帧偏移 | 长度 | 明文来源 | 编码变换 |
|---|---:|---|---|
| 6..105 | 100 | HostURL | XOR `{FC,CF,AB}`，本段从 key[0] 开始 |
| 106..107 | 2 | FTPPort，u16LE | 明文 |
| 108..127 | 20 | FTPLogin | XOR，同上重置 key |
| 128..147 | 20 | FTPPasswd | XOR，同上重置 key |
| 148..167 | 20 | VersionFile | XOR，同上重置 key |

正文由五个INI字段按CP936生成，按字节截至len-1并补NUL（可截断GBK双字节，保持原生拷贝语义）；`VersionMismatchBodyHex` 提供有效162B明文时优先覆盖正文。旧“无抓帧正文就不发A8”与“非ASCII仍未修”已过期。

FTPPort：70000→4464、-1→65535、垃圾→0、缺键→21，不钳制。版本比较源是 `Version`，非VersionFile；原生 `sscanf("%u.%u.%u")` 取三段，探针 `1.04`→1.4.0、`1.02.03.99`→1.2.3。重写按合法0..255整数段解析、缺尾段补零；缺键/垃圾段gate-off，不复刻原生缺键时不稳定的栈残留。编译默认串不代表发行INI。

### 列表：`F4 06`

格式：`C2` + 总长 u16BE + `F4 06` + count u16BE + 每条 4 B（code u16LE、load、**PasiveServer**）。单条抓帧示例（该服 PasiveServer=0，故末字节 0）：

```text
C2 00 0B F4 06 00 01 14 00 07 00
C2 00 08 FF 01 00 00 00
```

空表为 `C2 00 07 F4 06 00 00`；伴随帧仅在 count>0 后出现。**业务含义静态封死（2026-10-31）**：构造点在 VM（列表构造 `sub_140015A80` = `jmp sub_1407C81EF`）；家系参照源 MuEmu S13 `CCServerListRecv` 与 IGCN S9.5 `SCSendServerList` 均只发列表帧、无任何伴随帧（IGCN 的 News 是 `C1/C2 FA`，与本帧 `FF 01` 无关）⇒ 该帧为 MUDevs 自有，语义只能走真客户端对拍。

原生门：JS 心跳在 10 秒内、`::s != -1`、JS load≤1024、条目 SHOW 且 GS 心跳在线。负载 1024 放行、1025 空表已有活体验证；链断后的下一次请求可立即空表。逆序文件30/29/20的原版探针返回20/29/30，按code升序；520个在线SHOW条目的探针仅回8B `C2 00 08 FF 01 00 00 00`，不出F4 06，进程存活。重写已对齐这两个行为（`VisibleServers` / `ClientSession.SendServerListAsync`），非保守猜测。

**末字节 PasiveServer 活体定案（2026-10-31，A-5）**：解析器 `sub_140016000` 把第 2 列数值存进记录 `type@53`；历史抓帧全部 PasiveServer=0，无法区分「硬编码 0」与「携带 type@53」。探针 `probe_f406_flag.py`（输出 `probe_f406_flag_out.txt`）两轮换位实验：PasiveServer 1/3/0 ⇒ 末字节 1/3/0；换位 3/1/0 ⇒ 末字节 3/1/0，逐条跟随 ⇒ **F4 06 条目 = code u16LE + load + 记录 type@53（PasiveServer 原值），构造器（VM）不加变换**。重写第 4 字节**已落码闭合（2026-11-04）**：条目第 4 字节 = `(byte)entry.PasiveServer`（u8 截断同 +53 字节存储），自检 `ServerListEntryTypeByte` 换位断言 + 重写侧 wire 复跑 `probe_f406_flag_rewrite.py` 两轮与原版逐条同形；剩真客户端对拍（现状册 §二 A-5 行）。家族佐证：S18/S20 ServerList.dat 表头注释（0 PVP/1 Non-PVP/2 Gold-PVP/3 Gold-Non-PVP）、IGCN `btPlayType`、MuEmu 同位 type 字节同语义。

### 选服：`F4 03`

原生只取请求 `frame[4]` 一个字节作 code（`sub_1400047C0` / `FUN_140015e60`），不是 u16。回复 `C1 16 F4 03` + address[16]@4 + port u16LE@20，总长 22 B。未知、HIDE、离线或 JS 门失败时静默；没有“地址为空则不回”的额外门。

原生静态门顺序见恢复 C 的 F4 03 分支及 `sub_140015950`：先 JS 状态/负载检查，再 socket 句柄，再目标 SHOW/online。原版地址 NUL 后可含未初始化残留，重写补零，不复刻垃圾字节。

## 四、UDP 心跳

接收解析为 `sub_140011670`，分发为 `sub_140016900`：4096 B 累积缓冲、C1/C2 双头；不足 3 B 暂不解析，声明尺寸合法范围 3..4096；未到齐等待，头/尺寸错误清整个4096B累积区、归零长度并继续接收，同批后续合法帧一并丢弃（T-1已定案同形）。只派发以下两种 head：

| head | 最小业务布局 |
|---|---|
| `01` GS | code u16LE@4、负载 byte@6、4×u16LE 统计@8..15 |
| `02` JS | load u32LE@4..7 |

心跳不回包，也不校验来源：原生recvfrom收取但不消费远端sockaddr，重写 `DispatchUdpFrame` 同样无源门；**P0063 已于 2026-10-31 收口为可选加固**——重写新增 `HeartbeatAllowList` INI 键（缺省空 = 本段原生全收形状），配置后名单外数据报在进入累积器前丢弃并记 PACKET_LOG，重写 `ReceiveUdpAsync` 入口生效。原生短帧和缺少 head 字节可能过读；重写拒绝/安全读取属于有意差异。超长数据报与底层接收错误可产生 10040 诊断，不应当作我方发明的 UDP 回包。

## 五、服务器表

`sub_140016000` 使用 MemScript token 流（词法 `sub_14000EE90`、数值 `sub_14000F250`），每行职责是六个 token：code、PasiveServer、name、address、port、SHOW/HIDE；记录可以跨行。`end`、SHOW 按大小写敏感比较；重复 code 首条胜出。成功打开后才清旧表，读取失败保留旧值。

原生记录 72 B：code@0 u16、name[32]@2、address[16]@34、port@50、SHOW@52、type@53、online@54、tick@56、load@60、四项统计@62..69。文件承担静态身份，在线性来自心跳；PasiveServer 不等于动态负载字段。

原生重载重建记录；重写保留存续 code 的心跳，是已登记差异。源配置和部署 ServerList 的地址可不同，客户端实际端点不能从源码样本推定。

## 六、准入与自动封禁

`fnCondition` @ `0x140010C20` 结合 IP 封禁表与每 IP 并发表；不存在此前误判的子网 ACL/前缀树。

| 结构 | 关键字段 |
|---|---|
| IP 记录 map，节点 136 B | IP key@32、ip[16]@64、累计连接数 u16@80、HWID@88、tick@120、strike@124、enabledType@128 |
| 并发 map | 当前连接数 u16@80；accept 增、断线减、零时删除 |
| 连接槽，112 B×10000 | ip[16]@16、HWID@32、socket@64、连接 tick@88、收包 tick@92、1 秒窗包数@100、窗口 tick@104 |

梯子 `sub_1400013F0`：首次插入 count=1 直接放行；type 4 直接拒绝；其余判断为 `(count<5 || type!=0) && (type!=0 || ++strike<5)`，通过后 count++。因此 type 0 第六连硬封，type 1/2/3 会短路梯子检查，并非“累计计数继续增加所以第六次仍封”。独立的并发/包速率/非法帧门继续有效，其他路径仍可把 type 改为 4。

type 1 为 HWID 登记，type 2 为 Allow，type 3 为关闭当前连接但不阻止下一次重连，type 4 为拒绝；`sub_140001920` 可覆盖记录类型。原生 map 不衰减；手动 ban 文件是重写扩展。

**GUI 运维面定案（2026-10-31 多赛季轮，伪码 `0x1400043A0`）**：原版 Subsystem=GUI，对话框里两个运维按钮——① **Allow IP**：取选中 IP 调 `sub_140001B10` 后弹 "Allow IP sucefully"（原文拼写），与 E-13 是**同一个置 type2 函数**，语义已在重写 E-13 落码；② **Save IPS**：遍历 IP map，把 type∈{3,4} 的记录以 `*<ip>` 行写入 BANNED_IP 槽的 `.\BANNED_IP\<yyyy-mm-dd>.txt`（写槽函数 `sub_14000E910`/`sub_14000EA60`，与 LOG 同一双槽机制），随后 "Save IPS sucefully"。**BANNED_IP 文件在原生只有这一个写出方、无任何加载器** ⇒ 重写不移植 GUI 即自然无此文件，运维动作由 E-13 + 重写手动 ban 文件扩展承接，属有意差异，不再列为缺口。每日 LOG 落盘（同 `.\%s\%04d-%02d-%02d.txt` 机制）重写 `ServerLog` 已同形（LOG/PACKET_LOG 按日滚动）。

每连接 1 秒定窗，`++packetCount >= MaxPacketPerSecond` 时限速断开；并发门为当前数严格小于 MaxIpConnection。原生连接上限 0 为全拒，重写钳为 1 是有意防呆。

## 七、日志、配置与保留差异

原生日志行为为 `HH:MM:SS <正文>`，无毫秒和级别；简中环境 ANSI/CP936。原生两个槽分别用于 LOG 与 GUI Save IPS 的 BANNED_IP，PACKET_LOG 是重写扩展。GUI 导出不是 ban 文件加载器。

原生用 ANSI INI API、相对 CWD；重写默认配置相对程序目录。当前数值语义以 Windows 实测与 `IniDocument` 为准：十进制默认、小写 `0x` 十六进制、无八进制、非法字符处截断、首键优先、剥一对外围引号。旧 Wine/base-0 推断的 `0010→8` 不再采用。

原生配置中的授权键、无数据库消费者的沿袭键、启动器更新字段分别按职责处理：FTP 五字段用于生成公告，不代表 CS 自己下载文件；授权壳不移植。E-13 已归键，不能再列作“Launcher 候选未实现”。原生调用点和 VM 加载位置仍有缺口，统一登记在现状文档。

整理前完整原文保存在 `build/cs-doc-consolidation-20261029/evidence-before-consolidation.zip`；原始伪码、抓帧和实验输出未删除。

## 八、timer、多赛季与职责边界

### timer与JS链

| 原生分支 | 已定案职责/地址 | 尚缺 |
|---|---|---|
| WM_TIMER `'d'` | 心跳老化；S20 `140013490` / S21 `140016510`，两处tick差>0x2710；online/offline边沿触发，老化清旗标后允许再次online（D-13） | 见下方活体采样 |
| `'e'` / `'f'` | GUI重绘 / 10000×112B连接槽扫描，accept tick差>0x493E0（300s）踢线，`ConnectServerTimeoutProc:84` | 见下方活体采样 |
| `'g'` | `sub_140003E20`见 `::s==-1` 即拨；`sub_140002FB0`错误10035视为进行中，10060/10061静默关链，其他错误记日志；收发各512KB | 半开黑洞窗口 |
| `'g'`内监视 | `sub_140013E50`（2026-10-31 反编译钉死）：大门= `now - [+0x1000BC] ≥ 0x1B77400`（8h）→ 条件 `sub_140003150`（= `*(对象+16) != -1`，即 **socket 无效**）不成立才继续 → 5s重入门（`now - [+0x100078] ≥ 0x1388`）→ `TerminateThread(+0x1000D8)` + `CreateThread(sub_140013FB0)`，两个tick字段同时重盖。**只在断线时重建**：链路在线（socket≠-1）时监视器什么都不做 | — |
| 重建线程 `sub_140013FB0` | `while(socket==-1)`：反复调 `sub_140013870(对象, qword_14062BAF0, wMsg=1025, 1, 对象)`（非阻塞拨号注册），成功即退；失败则 `++[+0x1000D0]` 计数无限循环 —— 原生对「拨号线程卡死」的看门狗就是上面的8h强杀重建 | — |
| `'h'` | 跳VM区 `140BC4585` | 职责未恢复 |

**2026-10-31 静态二次封死 + 活体采样**（样本脚本 `.probe_cs/_p2_timer_sampling.py`、`_p2_g_dial_confirm.py`，输出 `_p2_sampling_out.txt`/`_p2_g_confirm_out.txt`）：

- **VM 封锁定案**：`sub_14000E690`（SetTimer 注册路径）反汇编首指令 `jmp loc_140E9874E`（VM 区，0x140E9874E ≫ .text 上界 0x140515000）；列表构造 `sub_140015A80` 同为 `jmp sub_1407C81EF`。SetTimer 第三参与伴随帧构造都在 VM 内，S21 静态不再可取；S20 重建 i64 的 user32/kernel32 引用为 0（旧证）。
- **'g' 拨号周期 = 10.0s（长窗确认）**：假 JS accept 即关保持 `::s==-1`，75s 窗口 7 次拨号、6 个相邻间隔全部 10.000/10.016s，无离群 ⇒ 'g' 周期 10s 钉死；与手册既有「原生重连样本约 4–5 秒恢复」（10s 周期的均值）互证。重写退避 1..30s 与原生固定 10s 每拍重拨的差异，现在有明确原生参照值。
- **'d' 老化周期 ≈1s**：心跳停喂后 offline 边沿在 10s 门限后 **0.52/0.94/0.94s** 出现（3 周期取样，含 ~0.15s 轮询抖动）⇒ 'd' 是独立快 timer（≈1s 级），不是 'g' 的 10s 拍。重写的心跳有效性只取决于 10s 窗口本身，与 'd' 采样周期无耦合。
- **'f' 踢线窗口 ≈2s 级**：闲置客户端在 **300s 门限后 δ≈1.3–1.9s**（单样本，含 0.5s 探测粒度）被踢 ⇒ 'f' 周期 >1.9s，量级 2s；单样本只给下界，不再加采。'e' 为 GUI 重绘，无服务端行为耦合，不采。
- **T-2 决策**：原生监视器只覆盖「断线且拨号线程卡死」一类（8h 才看一次、5s 重入门），链路在线时对半开黑洞同样无能为力（与 P-2/3 半开窗口同源）。重写 await 模型对该失败类的结构性覆盖 = OS 连接超时（约 21s SYN 上界）+ 有界队列溢出强断（`ForwardHardwareId`）+ 写失败传播重连，恢复速度快于原生 8h，且不断线不产生误杀 —— **不添加额外活性监测**，登记为「覆盖面等价、恢复更快」的有意差异。原生 `TerminateThread` 强杀不移植（本仓无阻塞拨号线程可杀）。

重写 `JoinRetryDelayMilliseconds` 为1/2/4/8/16/30s退避；`Supervise`对异常重启，不能据此称原生也有退避。

JS链为 `off_1400230E0` / wMsg1026；分帧器 `140003160` 调 `+0x100020` 回调，转储槽指向 `14000E880 = nullsub_2`。合法JS→CS帧丢弃是原生行为。wMsg1025 / `unk_14052B820` 的 `1400122C0` 回调属于授权链，不能混用。

### 样本范围

| 样本 | 可用范围与限制 |
|---|---|
| S21 | 伪码、恢复C和部分原版活体为主基线，仍缺现状页所列真实客户端/周期证据 |
| S20.2-3 | `ida_db/s20/ConnectServerU.exe.i64`；同x64血统，用于UDP形状、10s老化、无DB面与无源校验交叉；重建引用图不能提供周期 |
| S9.5/S12/S13/S16/MuEmu | 源码功能族参照；S9.5与S12的CS源码37件md5全等，只计同一族；类存在不等于CS实例化 |
| S17/S18 | 配置/ServerList六列无新增面；S18串面有FE日志、MEMB_INFO、字段改名、无HWID正则等线索。S17脱壳件部分未物化，零命中不证明不存在；S21 FE00外层放行、内层默认日志，重写同形 |
| S19 | `E:/MU单机/S19/DV-Team(Season19.2-3)/3.ConnectServer/`；57项串探针零命中，只能记血统未判，不进入MUDevs比较分母 |
| OpenMU | 设计参照，不计函数覆盖分母 |

S17路径 `E:/MU单机/S17/[MUDevs Emulator FREE] Season 17.2-2/ConnectServer/`，S18路径 `E:/MU单机/S18/MUDevs S18.2-2 FULL Base - Free Version/ConnectServer/`。S17/S18均有MEMB_INFO查询串，S20取证无SQL/ODBC导入及MEMB_INFO串；结合当前重写无DB消费者，`ConnectServerODBC`按沿袭配置处理，不将旧季DB面算为S21缺失。

### 多赛季功能对照定案（2026-10-31 轮）

**家族判定**：S17/S18/S20/S21 的 CS 同属一个 eMU 代码系（S18/S20 脱壳件 PDB 路径均指向 `…\eMU\ConnectServer\…`，S17 无 UseControlIP/LauncherWEBZEN 等、逐季演进到 S20 全量）；S19 为 DV-Team（TrinityCore 派生，MySQL+双监听+ServerLink 分进程）异构；IGCN S9.5 与 `Sources S12` 源码逐字节同源（同一族计一）；MuEmu S13 为第三家族。S19 只记血统未判，不进比较分母。

**家族内逐项定案**（判据 = S21 原版 `dump/ConnectServerU.exe` 脱壳件串扫 + 伪码引用点）：

| 家族功能（S17/S18/S20 可见） | S21 原版 | 重写 | 结论 |
|---|---|---|---|
| BANNED_IP 每日封禁文件 + Save IPS | 串在（`BANNED_IP`、`Save IPS sucefully`）| 无文件 | GUI 导出面、无加载器（§六 定案）⇒ 有意不移植 |
| GUI Allow IP 按钮 | 串在（`Allow IP sucefully`）| 无 GUI | 与 E-13 同函数 `sub_140001B10`，语义已落码 ⇒ 有意不移植 |
| `[ServerList][CheckJoinServerState] joinserver is busy [%d/%d]` | 串在 | 同形 | = JS load 门日志；重写 SelfTest 断言字节级同形（`[1025/1024]`）|
| 每日 `LOG\` / `.\%s\%04d-%02d-%02d.txt` | 串在 | 同形 | `ServerLog` LOG/PACKET_LOG 按日滚动 |
| `[AntiDDos][SetHWIDInfo]` / `[BannedManualIP]…[file][line]` | 串在 | 同形 | `AntiDdosGuard` 两行日志已还原 |
| `[DefPack]` / `[0xF3]`/`[0xF4]` / `invalid packet (subhead)` | 串在 | 同形 | 分层帧处置日志 |
| F4 06 条目末字节 PasiveServer | VM 封死 ⇒ 活体定案 | ~~发 0，缺口~~ **已落码闭合（2026-11-04）**：重写发 `entry.PasiveServer`（换位断言 + wire 复跑同形，剩真客户端对拍） | 见 §三 A-5；S18/S20 表头注释同语义 |
| `ConnectServerODBC` / ODBC32 导入 | 键在 | 解析不连 | S21 原版无 SQL/MEMB_INFO 串，纯沿袭键 |
| `UseControlIP`/`DisconnectLog`/`AntiDDosLogs` | 键在 | 已处理 | 沿袭键，各自落码或按语义处理 |
| 授权壳（`EuropeLicenseServer`/`NewLicenseServer`/`LauncherSwitch`）+ MiniDumpWriteDump + Themida | 串在 | 不移植 | 既定范围（§七）|
| 新闻/公告帧（IGCN `0xFA`+`News.dat`）、XML 列表、`C1 00 01` 接入帧、UDP 55667、`LauncherProxyWhiteListIP`、MuEmu JS 队列门/5min 踢线/type 动态派生、S19 DB 黑名单/AccountAllowed | **S21 原版无**（`News`/`MEMB_INFO`/`mysql`/SQL 串全 0 命中；白名单仅 01FF/05/F4/FE）| — | 外来家族功能，不计 S21 缺口分母；仅作可选增强清单（现状页 §三）|

有意差异：GUI/Save IPS/minidump/许可壳不移植；PACKET_LOG、手动ban文件、状态/停止文件为扩展；5s组帧期限、极短帧安全处理、零并发上限钳制、热重载保留心跳为既定策略。`MaximumPacketSize`仅诊断，不改2048B门。S16的GS-TCP/DB列表/DisplayID及旧季加密/XML不纳入S21待办。旧117项/81项比例混合职责，不能用于当前完成率。

## 九、补充证据索引

| 结论 | 原始材料 |
|---|---|
| S20/S21静态交叉、timer五路、T-1/P0063/D-13 | [D-S20取证](../../build/cs-gap-audit-20261030/D-S20脱壳件取证.md)；`.ida-mcp/dyn/_s20cs_probe{1..10}.calls.json` |
| A-5 F4 06 末字节=PasiveServer（两轮换位） | `.probe_cs/probe_f406_flag.py`、`probe_f406_flag_out.txt`（2026-10-31，原版侧）；`probe_f406_flag_rewrite.py`、`probe_f406_flag_rewrite_out.txt`（2026-11-04，重写侧同形复跑）|
| GUI Allow IP/Save IPS、BANNED_IP 无加载器、日志双槽 | 伪码 `0x1400043A0`（DialogFunc）、`0x14000E910`/`0x14000EA60`（槽开/写）、`0x140001B10`（置type2）|
| S17/S18/S20 eMU 世系（PDB） | 三者脱壳件内 `…\MuOnline-MultiVersion\SourceCode\eMU\ConnectServer\…\ConnectServer.pdb`（EX1722T/EX1822/EX2023）|
| 版本/排序/超量列表/FTPPort探针 | `.probe_cs/probe_d20_c15.py`、`probe_d20_c15_out.txt`、`probe_out.txt`，隔离44505/55558；不沿用为当前部署端口 |
| JS空回调 | `S21/_s21_re/dumps/ConnectServer/process_7776/140000000.ConnectServer.exe`；原生伪码 `140002FB0/140003160/140003E20/140001CB0/140004B90/140010280` |
| 修复与交付文件快照 | [统一总账](ConnectServer_现状与功能对照.md) §一/§四（逐轮原文在 git 历史）；不以历史探针代替新构建测试 |

部分原始材料在忽略目录或本机外部样本路径，新克隆不保证具备；静态、原版探针、重写台架和真实客户端结果分层使用。
