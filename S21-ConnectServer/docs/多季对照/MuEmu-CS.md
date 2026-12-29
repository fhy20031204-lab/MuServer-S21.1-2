# MuEmu-CS × S21 主侧 ConnectServer 对比（2026-10-25）

> ★ **2026-11-04 迁移注记**:本件由 _函数对照表/connect/ConnectServer-多季对比/ 或 _功能面对照/connect/cs-multiseason/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> ★ **2026-11-06 覆盖注记**:本册 **M-16 的结论已被 A-5 推翻**——M-16 称「S21 原生该字节为 padding、主侧恒 0 随 S21 正确」,而 A-5 活体换位探针钉死原生第 4 字节携带记录 type@53(PasiveServer),主侧硬编码 0 是真缺口;已按 2026-11-04 落码闭合(第 4 字节=`(byte)entry.PasiveServer`,自检换位断言绿,`SelfTest.cs:1703-1738`),本册附录 A.1#3 的收口记录为准,M-16 正文行按历史快照读。其余 M 行不受影响。

> lane：cs-lane-muemu（只读分析，未修改任何源码 / 未执行 git / 未 build）。
> 参考语料：`E:\IGCN S21\参考-MuEmu-CS\_函数对照表\`（MU.Connector 42 函数 / CSEmu 116 函数 /
> MU.Network 2640 / SimpleModulus 170 / PacketHelper 23，含根目录 `03-安全与缺陷发现.md`）。
> 主侧被测面：`S21-ConnectServer/src/` 生产文件（引用行号为 2026-10-25 读码时状态）。
> 判定口径：只按职责与结构；码值/枚举/偏移/包长/变量名不作差异依据；三层分类
> ①=S21 原版也有而主侧无（真缺口）②=参考季独有（不算缺陷）③=主侧自身错误；
> 已登记项（16 号报告 117 条 + 20 号报告修复轮 + 既有意分歧清单）不重复上报。
> S21 原版真值抽查口：`ida_pseudo/ConnectServer_pseudo/`。

## 〇、一页结论

**总判定：MuEmu-CS 一路未发现新缺口（①×0）、未发现新缺陷（③×0）。** 本参考季的价值全部落在
「跨季验证」：主侧 CS 的四类回帧、CS 面明文、0xFA 归属、ini 键面，在另一个季度的实现里得到
结构性背书；同时识别出 4 个「若按参考季口径会误判/误改」的防误判点（P2）。

**Top 5 发现**

1. **【验证·P2】四类回帧与参考季 CSEmu 逐字段对齐。** F4 03 回帧「16B 地址 + u16 端口」与
   CSEmu `SServerInfo` 逐字段一致（`CSEmu/01:540-541,673-684` vs `ClientSession.cs:532-550`）；
   F4 06「2B 高低条数 + 4B/条目 + 只列可见服」与 `SServerList`/`ServerDto` 同构
   （`CSEmu/01:530-531,588-598,196-198,427` vs `ClientSession.cs:464-482`、
   `ConnectServerHost.cs:101-113`）；「连上即发连接结果、先于客户端任何请求」与
   `WZConnectServer.OnConnect→SConnectResult(1)` 同构（`CSEmu/01:137,168-176` vs
   `ClientSession.cs:80-85`）。
2. **【验证·P2】0xFA/00 反外挂预共享密钥包是 GS 面协议，CS 面不应承接。** S21 原版 CS 全库
   grep `0xFA` 仅 2 处且均误命中（GUI 颜色 `0xFAFAFA`、混淆常量 `0xFAFC451`，shard_000/008）；
   DataRecv 白名单 `0x01FF/0x05/0xF4 03|06/0xFE 00`（16 号报告 §六.1.1）不含 0xFA；参考季
   AntiHack 工厂在 MU.Network（GS 协议库，`MU.Network/02:37-38,70,81`），CSEmu（CS 模拟器）
   不注册任何 AH 消息（`CSEmu/01:404-417`），连接器 `ProtocolCoreBDll` 在客户端 B 类协议路径
   拦截（`MU.Connector/01:40,244-254`）。⇒ 主侧 CS 无 0xFA 处理是正确形态（分类②）。
3. **【验证·P2】CS 面明文得到双参考季背书。** CSEmu 监听器 `useRijndael=false`
   （`CSEmu/01:136,159-163`）；连接器的 XOrData 32B 链式异或（`MU.Connector/01:36,193-203`）、
   Rijndael/ECB（`:49,358-364`）、SimpleModulus（`03-安全:15`）均作用于客户端↔GS 的 B 类协议
   链路。主侧 CS 出/入站全明文 C1/C2 正确（A8 体内 XOR {FC,CF,AB} 是正文混淆，非传输加密）。
4. **【验证·P2】伴随帧 `C2 FF 01` 与版本门（0x05/`raw[1]==6`/A8）均为 S21 原版独有行为，
   参考季没有。** CSEmu 回列表后无任何伴随帧、OnConnect「无鉴权或版本校验」
   （`CSEmu/01:174`）。若按参考季口径会误判「主侧多发一帧 / 版本门多余」而误删——主侧
   `count>0` 才发伴随帧（`ClientSession.cs:487-496`）、版本门复刻 S21 伪码
   （`ClientSession.cs:366-392`）均正确（16 号报告 §七.⑮/§六.4 已验）。
5. **【验证·P3】参考季缺陷反向印证主侧健壮性。** CSEmu `ServerInfoHandler` 对越界 Index 直接抛
   `IndexOutOfRange`（`CSEmu/01:429,471`；`03-安全:25`）；主侧 F4 03 对未知/不可见/离线/
   JS 忙一律静默扣留（`ClientSession.cs:504-519`），不抛异常——且与 S21 原生静默一致。

**统计表**

| 类别 | 条数 | P0 | P1 | P2 | P3 |
|---|---:|---:|---:|---:|---:|
| 新缺口（规则①：S21 原版也有、主侧无） | 0 | 0 | 0 | 0 | 0 |
| 新缺陷（规则③：主侧自身逻辑错误） | 0 | 0 | 0 | 0 | 0 |
| 跨季验证（结构性背书 / 防误判） | 10 | 0 | 0 | 4 | 6 |
| 参考季独有登记（规则②，不算缺陷） | 8 | — | — | — | — |

**给 team-lead 的一处简报订正**：任务简报写「greeting（C1 04 02 01）」。主侧实际是两个帧：
连接握手 greeting = `C1 04 00 01`（`ClientSession.cs:85`，accept 后即发），版本相符回帧 =
`C1 04 02 01`（`ClientSession.cs:378`）。两者都在，功能无缺。

## 一、发现明细

> 「参考季证据」列同时给对照表文档行号（`_函数对照表/…md:N`）与源码 file:line（对照表「行」列）。
> 三层分类列：①=真缺口 ②=参考季独有 ③=主侧缺陷；「跨季一致/主侧更健壮」为验证类标注。

| 编号 | 类别 | 职责描述 | 参考季证据 | 主侧对照 | 三层分类 | 分级 | 备注 |
|---|---|---|---|---|---|---|---|
| M-01 | 验证 | 连接握手顺序：accept 后立即下发连接结果，先于客户端任何请求 | `CSEmu/01:137`（WZConnectServer.cs:21）OnConnect 转 CSSession 后立即回 SConnectResult(1)；深度注 `:168-176`「这是客户端拿到列表前的第一个下行封包」；`S2C.cs:14-19`（`:527,560-564`）结果码 1=握手成功 | `ClientSession.cs:80-85` RunAsync 首行即写 `C1 04 00 01` | 跨季一致 | P3 | 参考季结果为单字节；主侧 4B 信封随 S21 伪码（16 号报告已验），字节形态不作差异依据 |
| M-02 | 验证 | F4 06 列表帧：2B 高低条数 + 4B/条目 + 只列可见服 | `S2C.cs:29/32` CountH/CountL（`CSEmu/01:530-531,588-598`）；`ServerDto.cs:12-18` Index u16+Load u8+Type u8（`:196-198,202-216`）；`MainServices.cs:19`「只下发 Visible=true 的条目」（`:427,441-449`） | `ClientSession.cs:464-482` count u16 BE@5 + 条目 code u16 LE+load u8+0x00；`ConnectServerHost.cs:101-113` Visible+心跳在线过滤 | 跨季一致 | P3 | 条目宽 4B、条数宽 2B、可见过滤三项全对；唯一差异是条目第 4 字节用途（见 M-16）。注意：MU.Network 的 8B ServerDto（`MU.Network/01-1:753-757`）属 `CSOpCode.ChannelList` 频道列表（`:2634`），不是 F4 06，不参与本对比 |
| M-03 | 验证 | F4 03 单服查找回帧布局：16B 地址 + u16 端口 | `S2C.cs:75/78` SServerInfo.btAddress[16]+Port u16（`CSEmu/01:540-541,673-684`）；请求侧 `C2S.cs:23` CServerInfo.Index（`:227,249-256`） | `ClientSession.cs:532-550` `C1 16 F4 03` + IP[16] + port u16 LE，共 22B | 跨季一致 | P3 | 字段序列逐项一致；主侧另加 S21 四门（存在/可见/心跳/JS 在线且 load≤0x400，`:509-513`），参考季无 JS 概念故无此门 |
| M-04 | 验证 | 伴随帧 `C2 FF 01`：S21 独有，count>0 才发 | CSEmu 回列表后无任何伴随帧：S2C.cs 26 个回包类型无 FF 01（`CSEmu/01:519-552`）；`MainServices.cs:19-30` 两个列表重载均只回一帧 | `ClientSession.cs:487-496` count>0 时发 `C2 00 08 FF 01 00 00 00` | ②（参考季无）·S21 有·主侧有 | P2 | 防误判：若按参考季口径会删伴随帧。S21 运行期抓帧五点条件已验（16 号报告 §七.⑮），主侧复刻正确 |
| M-05 | 验证 | 版本门（0x05 帧 / `raw[1]==6` 门 / A8 信封）：S21 独有 | CSEmu「结果码固定 1，无鉴权或版本校验」（`CSEmu/01:174`）；MainMessageFactory 注册面无版本类消息（`:404-417`） | `ClientSession.cs:366-392` raw[1]==6 + raw[3..5] 三元组比对；不符回 C1 A8 168B（`VersionMismatchFrame.cs:10-19,82-107`） | ②（参考季无）·S21 有·主侧有 | P2 | 防误判：若按参考季口径会删版本门。C-13「Version 缺省不回帧」已登记，与本条不冲突 |
| M-06 | 验证 | CS 面明文：连接服面不做传输加解密 | `WZConnectServer.cs:15` useRijndael=false（`CSEmu/01:136,159-163`）；`Protocol.h:13` PBMSG_HEAD::setE 的 0xC3 加密封包头属 B 类协议（`MU.Connector/04:24`） | 主侧 CS 出/入站全明文 C1/C2（`ClientSession.cs:85/378/466-482/494/535-548`；A8 体内 XOR {FC,CF,AB} 为正文混淆非传输加密，`VersionMismatchFrame.cs:40-49`） | 跨季一致 | P2 | XOrData 32B 链式异或（`dllmain.cpp:249`，`MU.Connector/01:36,193-203`）、Rijndael/ECB（`:49,358-364`）、SimpleModulus 3B/8B 块（`03-安全:15`）均客户端↔GS 链路，CS 面不涉及 |
| M-07 | 验证 | 0xFA/00 反外挂预共享密钥包归属 GS 面，CS 不需承接 | `MU.Network/02:37-38,70,81` AntiHack：CAHCheck 5B 上行 / SAHPreSharedKey 32B 下行（AHOpCode.AHEncKey），「连接器收到后同步设置 m_Encryption/m_Decryption 的 Key」；CSEmu 不注册任何 AH 消息（`CSEmu/01:404-417`）；连接器 `ProtocolCoreBDll` 在 B 类协议路径拦 0xFA/00（`MU.Connector/01:40,244-254`） | 主侧 CS 无 0xFA 任何处理；S21 原版 CS 全库 grep 0xFA 仅 2 处误命中（GUI 颜色 0xFAFAFA / 混淆常量 0xFAFC451，ida_pseudo shard_000/008） | ② | P2 | 叠加 16 号报告 §六.1.1 白名单（无 0xFA）与 §〇.1 回帧集（无 0xFA 出站）⇒ 主侧维持现状，不得按参考季补 0xFA |
| M-08 | 验证 | 心跳超时剔除结构同构（常数不作差异依据） | `ServerManager.cs:18/113` LastPush + GetServerList「30 秒无心跳且可见则注销」（`CSEmu/02:85,97,139-142,262-263`）；KeepAliveHandler 令牌校验后刷新（`:94,230-231`） | `ConnectServerHost.cs:23,171-187,388-468,508-535` GS 16B/JS 8B UDP 心跳、10s 过期、2s 巡检只报一次 | 跨季一致 | P3 | 参考季 30s vs S21/主侧 10s、参考季惰性剔除（列表访问时）vs 主侧定时巡检——结构相同、常数不判差异 |
| M-09 | 验证 | 未知/越界服务器编号的降级行为 | CSEmu「编号越界会抛 IndexOutOfRange（未校验）」（`MainServices.cs:41`，`CSEmu/01:429,464-472`；`03-安全:25`） | 主侧 GetServer 返回 null → 静默扣留 + packet 日志（`ClientSession.cs:504-519`） | 跨季（主侧更健壮） | P3 | 与 S21 原生静默一致（16 号报告 §3.6 门序）；参考季抛异常是其自身缺陷（③的反面教材） |
| M-10 | 验证 | CS ini 键集合与参考季零重叠；标准端口一致 | 连接器 ini=补丁清单：MU 节 URL/Port/Serial/Version/WindowName、OFFSET 节 Send/Recv/CoreA/CoreB、JUMPS/CheckIntegrity/Call/WriteByte/ChangeAddress/VirtualizeOffset 节，ParserINI 键=十六进制地址（`MU.Connector/01:43-44,297-304,358-364`）；CSEmu 用 configuration.xml（apiKey/IP/IPChat，`CSEmu/05:24,42-43`） | 主侧 ConnectServer.ini 共 21 键（`ConnectServerOptions.cs:199-234`；`ConnectServer.ini:1-115`） | ② | P3 | 唯一共同值=CS TCP 端口 44405（CSEmu 硬编码 `CSEmu/01:163` vs 主侧默认 `ConnectServerOptions.cs:11`）✓；两套 ini 机制无共同键可对，INI 补丁机制见 M-15 |
| M-11 | ② | GS 经 TCP 注册 + apiKey 令牌鉴权 | `C2S.cs:30-46` CRegistryReq（Index/Address[16]/Port/Show/Token[16]/Name[16]/Type）（`CSEmu/01:230-236,258-308`）；`ServerManager.cs:38/47/88` Initialize(token)/Register/Keep 令牌校验（`CSEmu/02:90-94,183-200,230-231`） | 主侧无 TCP 注册面：ServerList.dat 静态文件 + UDP 心跳（`ServerListEntry.cs:43-99`；`ConnectServerHost.cs:115-187`） | ② | — | S21 原版同样无令牌注册；已登记 A-14 家族覆盖 |
| M-12 | ② | 注册后向全客户端广播重发列表 | `MainServices.cs:53` RegistryHandler 写表后遍历 Program.server.Clients 逐个推送（`CSEmu/01:430,474-484`） | 主侧仅客户端 F4 06 请求时回列表（`ClientSession.cs:284-287`） | ② | — | S21 原版同为请求驱动 |
| M-13 | ② | 好友上下线跨服转发（SCAdd/SCRem + ClientManager） | `MainServices.cs:67/74`（`CSEmu/01:432-433,497-517`）；`ClientManager.cs:15-39` AddServer/AddClient/RemClient/RemServer（`CSEmu/02:15-39,25-71`） | 主侧 CS 无好友面（S21 由 ChatServer 承担，独立进程） | ② | — | 参考季把 ChatServer 职责并入 CS 进程（第二监听 55980，`CSEmu/05:43`） |
| M-14 | ② | CS 进程内业务定时器（Gens 阵营排名） | `Program.cs:130` SubSytem 每 60s 醒、整点命中 0/2/8/12/18/22 重算贡献排名（`CSEmu/05:26,62-68`） | 主侧 CS 定时器=巡检/踢闲/热重载轮询（`ConnectServerHost.cs:199-201,356-386,508-568`） | ② | — | CSEmu 把 GS 业务合并进 CS 进程 |
| M-15 | ② | 连接器 INI 补丁机制（客户端内存 patch 全家桶） | ParserINI/StrToByteArray（`<name>` cmd 表 / 十六进制文本）（`MU.Connector/01:43-44,286-304`）；LoadBinFile 数据流重定向（`:48,338-349`）；CheckIntegrityS16Kor 恒返回 1 绕过完整性校验（`:45,311-313`）；MySendMessageW 吞 WM_DESTROY（`:47,328-336`）；Hook 族直接改代码页（`03-安全:14`） | 主侧无对应物（服务端不需要客户端注入机制） | ② | — | 客户端侧机制，与 CS 服务配置不可比；其存在只说明该 DLL 是客户端连接器而非服务端 |
| M-16 | ② | 列表条目第 4 字节=Type（PVP/NoPVP） | `ServerDto.cs:18`（`CSEmu/01:198,216`）；`ServerManager.cs:20` Type 0=PVP/1=NoPVP（`CSEmu/02:87,155-159`） | 主侧 F4 06 条目第 4 字节恒 0（`ClientSession.cs:480`，注释「padding byte retained for parity with native」） | ② | — | S21 原生该字节为 padding；ServerList.dat 第 6 列是 SHOW/HIDE 可见性而非 PVP 类型（`ServerListEntry.cs:32-37`），主侧随 S21 正确 |
| M-17 | ② | CSEmu 连 MySQL 持久化 | `CSDataBaseDto.cs:26` Password 明文默认空串（`03-安全:26`）；`Program.cs` 拼接连接串并写日志（`CSEmu/05:41`） | 主侧不触库（ConnectServerODBC 读入即弃，`ConnectServerOptions.cs:41`） | ② | — | S21 原版 CS 亦不连库 |
| M-18 | ② | 参考季 CS 无 JS 就绪门 / 无 HWID 帧 / 无封禁梯子 | CSEmu 无 JS 概念（`CSEmu/01:174`）；注册仅令牌无 HWID（`CSEmu/01:230-236`）；无 AntiDDos 模块（CSEmu 5 模块清单，`CSEmu/00:11-15`） | 主侧有 JS 三门 + 0x01 FF HWID + 梯子（`ConnectServerHost.cs:101-113,612-617`；`ClientSession.cs:303-327`；`AntiDdosGuard.cs:192-251`） | ②（反向：主侧随 S21 更全） | — | 三项均经 16 号报告逐功能验证，非缺口 |

## 二、协议期望核对（客户端视角的帧/字段期望 vs 主侧实际）

| # | 客户端/参考季期望 | 主侧实际 | 结论 |
|---|---|---|---|
| 1 | 连上后先收到「连接结果」再请求列表（CSEmu：SConnectResult(1)，`CSEmu/01:168-176,560-564`） | accept 后立即发 `C1 04 00 01`（`ClientSession.cs:80-85`） | 给齐 |
| 2 | 版本帧形状 `C1 06 05 v1 v2 v3`：`raw[1]==6` 门 + `raw[3..5]` 三元组；其他形状静默不回（S21 伪码 sub_140004B90，16 号报告 §六.4） | `ClientSession.cs:366-392`：raw[1]==6 才比对；非 6 直接 return；相符回 `C1 04 02 01`，不符走 A8 | 给齐 |
| 3 | F4 06 请求 → `C2 F4 06`：2B 条数（高/低字节）+ 4B/条目（编号/负载/第 4 字节）（CSEmu：CountH/CountL + ServerDto 4B，`CSEmu/01:530-531,588-598,196-198`） | `ClientSession.cs:464-482`：count u16 BE@5 + code u16 LE + load u8 + 0x00 | 给齐（第 4 字节随 S21 为 0，见 M-16） |
| 4 | 列表只含可见服（CSEmu：Visible 过滤，`CSEmu/01:448`；超时服已被剔除，`CSEmu/02:262-263`） | `ConnectServerHost.cs:101-113`：Visible && 心跳在线；JS 在线且 load≤0x400（S21 四门） | 给齐（JS 门为 S21 特有，参考季无） |
| 5 | 非空列表后跟伴随帧 `C2 FF 01`（S21 运行期抓帧；参考季无） | `ClientSession.cs:487-496`：count>0 才发 | 给齐（S21 口径，防误删） |
| 6 | F4 03 请求 → 16B 地址 + u16 端口（CSEmu：SServerInfo，`CSEmu/01:540-541,673-684`） | `ClientSession.cs:532-550`：`C1 16 F4 03` + IP[16] + port u16 LE；四门失败静默 | 给齐 |
| 7 | 版本不符 → 168B 信封：`C1 A8 05 ver[3]` + 100B XOR + 2B 明文 + 3×20B XOR（键 {FC,CF,AB}）（S21 sub_140004B90，16 号报告） | `VersionMismatchFrame.cs:10-19,82-107` 逐段复刻；正文=运行期全局，主侧不发明，可选 `VersionMismatchBodyHex` 注入 1:1 复现 | 给齐 |
| 8 | HWID 帧 `0x01 FF`：74B payload XOR {FD,48,FF} + GUID 式正则（S21；参考季注册包无 HWID 字段） | `ClientSession.cs:303-355`：同键异或 + 同款正则；失败写 type 4 + 断连审计 | 给齐 |
| 9 | 保活 `0xFE 00`：计数 + 日志，永不回帧（S21） | `ClientSession.cs:294-299`：同行为 | 给齐 |
| 10 | CS 面无加解密期望（CSEmu useRijndael=false，`CSEmu/01:159-163`；XOrData/Rijndael/SimpleModulus 均在 GS 链路） | 主侧 CS 全明文 | 给齐 |
| 11 | 0xFA/00 AH 预共享密钥：客户端从 GS 收（参考季 AntiHack 工厂在 MU.Network/GS 协议库，`MU.Network/02:70-81`；连接器在 B 类路径拦截，`MU.Connector/01:244-254`） | 主侧 CS 不承接；S21 原版 CS 亦无 0xFA（全库 grep 仅误命中） | 正确不接（分类②） |

## 三、跨季验证结论（对已登记有意分歧项的支持/削弱，一句话每条）

- **A-14 CS→JS 拨号链缺失**：中性——参考季 CSEmu 无 JoinServer 概念（GS 直接 TCP 注册到 CS），无可比对象；但其「服务器在线=近期心跳」口径与主侧 UDP 心跳同构（M-08），弱支持「心跳即在线」的多季实践。
- **A-12/E-09 MaxIpConnection=0 防呆 clamp**：弱支持——参考季 CS 无每 IP 并发闸（Register 无并发限制，`CSEmu/02:186-201`），该闸确为 S21 特有，clamp 决策不受参考季挑战。
- **C-13 Version 缺省 1.05.91 不复刻**：支持——参考季完全无版本门（M-05），「版本门是 S21 原版特有层」获第三方佐证，缺省不回帧无跨季风险。
- **B-17/B-18 原生越界读不复刻**：反向支持——参考季 CSEmu 同样缺客户端输入校验（越界 Index 抛异常，M-09），主侧 decoder/查找路径加严属可辩护的跨季改进。
- **A-27 PACKET_LOG 独立通道**：弱支持——连接器自带 ParsePacket.log 独立包日志（`MU.Connector/01:359`），「包日志独立通道」是多季常见实践。
- **A-32 无头关停**：弱支持——CSEmu 为控制台程序（exit/quit/stop 命令循环，`CSEmu/05:42`），主侧 CancelKeyPress/stop.request 同属无头控制台形态。
- **D-12 UDP 单帧 vs 4096B 累积缓冲**：中性——连接器 ParsePacket 的流式多包循环仅涉 TCP 客户端侧（`MU.Connector/01:42,272-282`）；主侧 TCP 面本就是 decoder 流式累积，UDP 单帧决策不受影响。
- **D-17 热重载保留心跳**：中性——CSEmu 无热重载（配置仅启动时加载，`CSEmu/05:39`）。
- **D-18 RequireJoinServerForList=false**：中性——参考季无 JS 就绪门。
- **E-12 93B 授权链帧（C1 5D 50）**：中性——参考季注册包无 HWID 字段（M-11），无对拍对象。
- **E-15 GUI 面板**：中性——CSEmu 无 GUI（纯控制台）。
- **B-22 DataSend 2048 上限 + 480/450 审计点**：中性——参考季无对应审计点。
- **B-03/E-08 关管控闸不关封禁**：中性——参考季无封禁梯子（M-18）。
- **F4 06 条目顺序（D-20）**：中性——CSEmu 遍历字典序（`CSEmu/02:240-242` 无缓存快照），与 S21 map 键序/文件序之争无可比性。

## 附：本报告使用的方法与边界

- 只读分析：未修改任何源码、未执行 git 操作、未执行 build；总工具调用 31 次。
- MuEmu-CS 的正确定位：`MU.Connector` 是**客户端侧连接器 DLL**（钩 OutputDebugStringA/
  GetStartupInfoA、收发包钩子、ProtocolCoreA/B 钩子、INI 补丁），`CSEmu` 是**参考季自带的
  ConnectServer 模拟器**（44405 监听 + TCP 注册 + 心跳 + 好友转发），`MuEmu`/`MU.Network`/
  `SimpleModulus`/`PacketHelper` 主要是 GS 面与协议库。故本报告以 CSEmu 为「客户端视角对 CS
  的协议期望」主证据，MU.Connector 仅取其加解密/钩子/INI 机制作交叉印证。
- 未深挖区域（按任务简报约束）：PacketHelper/SimpleModulus 的算法内部、MU.Network 2640 个
  GS 面函数、MU.Connector 02/03 册（客户端日志与崩溃转储，与 CS 面无关）。
- 证据行号均来自 2026-10-25 实读；`ida_pseudo/ConnectServer_pseudo` 的 0xFA grep 为全库
  （shard_000.json / shard_008.json 两处命中，上下文已人工复核为误命中）。


---

## 附录 · 同域稿 CS-MS-MuEmuCS(2026-10-25)合并(2026-11-04 整理轮并入,原文已退役)

> 原 `_功能面对照/connect/cs-multi/CS-MS-MuEmuCS.md` 与本册同域同日高度重叠,独有内容压缩如下;状态列均为 **2026-11-04 现值**。

### A.0 语料范围订正(重要)

- `_函数对照表/MU.Connector/` 是 **C++ 客户端注入式 DLL**(Hook WSASend/recv、XOrData/BuxConvert、INI 内存补丁、MiniDump,dllmain.cpp 42 函数全是客户端进程内钩子),**不是 ConnectServer**。
- MuEmu 的 CS 对应物 = **CSEmu(C#)**(网络引擎在 SimpleModulus/WebZen);本册及附录均以 CSEmu 为"老季 CS"真身。MU.Connector 仅作协议面背景(XOrData 32B 链式异或、BuxConvert `{FC,CF,AB}` 与原生 CS 的 HWID 键 `{FD,48,FF}`、A8 body 键 `{FC,CF,AB}` 同族,但属客户端侧)。

### A.1 当轮 TOP 发现 → 2026-11-04 终值

| # | 当轮发现 | 终值 |
|---|---|---|
| 1 | HWID 校验失败不断线(P2) | **已闭合**(HWID-01:354 审计后立即断开) |
| 2 | UDP 只收 C1+无逐帧尺寸闸(P2) | **已闭合**(并入 D-12:4096 累积/多帧/声明门/回搬) |
| 3 | F4 06 第 4 字节 Type 待证(P2*) | **已收口 = A-5**(10-31 换位探针钉死 type@53;重写第 4 字节已于 2026-11-04 落码闭合=entry.PasiveServer,剩真客户端对拍,总账 §二) |
| 4 | UDP 收包异常日志串不一致(P3) | 已闭合(日志面按原生复刻) |
| 5 | 热重载后 online 复跳日志丢失(P3) | 已闭合(边沿触发状态日志重设计) |
| 6 | `_serverReportedOnline` 只增不减(P3) | 已闭合(N-03/D-13 同源;幽灵 offline 仅日志,键受 ushort 限) |
| 7 | 老季独有登记:55980 第二监听/好友 SCAdd·SCRem/TCP 注册+apiKey/注册即推列表/SimpleModulus·serial/SConnectResult(0xFF00)/XML/Gens 线程/exit·quit·stop 控制台/FreeIndex 999·MaxUsers | 全部维持"老季独有,不计我方缺陷"(原生业务层关键词 0 命中,见 A.2) |
| 8 | 老季无而 S21 实装:AntiDDos/并发闸/限流/版本闸+A8/0x800 门/万槽/热重载/UDP 心跳 | 维持(主侧超集) |

### A.2 检索台账(原生伪码业务层,10 shard 全扫,独有硬证据)

Chat=0 · Friend=0 · Serial=0 · Modulus/Rijndael=0/0 · Token/apiKey=0/0 · Gens/Ranking=0/0 · Version=0(15a §G8 同) · 44405/55980/55557=0(端口在 .rdata,预期内) · Register=6(全 CRT,无业务注册) · `sub_140015950` 3 命中(**无"注册即推送列表"载体**) · `sub_140016900` 2(UDP 心跳方向确认) · `sub_140016000` 2(ServerList.dat 文件源确认)。
精读:`0x1400047c0` 分发(case 1 键 `{FD,48,FF}`)· `0x140011670` UDP 线程(尺寸闸 `n3_1-3>0xFFD`)· `0x1400159A0/0x140015FA0` GS/JS online(偏移与实现逐一吻合)· `0x14000fc60` GUI(排除推送猜想)· `0x140015A80` F4 06 构建器(虚拟化 thunk → 后由活体抓帧+换位探针收口)。
检索卫生:未引用 S21/ServerSource 旧快照;"老季有"结论全落 `E:/IGCN S21/参考-MuEmu-CS/` 实源 file:line;0xFA 的 2 处 shard 命中人工复核为误命中。
