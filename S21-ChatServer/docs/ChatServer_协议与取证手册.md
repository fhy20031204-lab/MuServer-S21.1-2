# S21 ChatServer 协议与取证手册

2026-10-30 源码核对整理。只保留已定案语义和可复核证据；当前功能与待修状态统一看 [现状总账](ChatServer_现状总账_2026-09-17.md)。原加密推导中的 XOR-only、EDE3、双侧 W1 等被推翻结论已删，不能再作为实现依据。

## 一、样本与跨季证据边界

| 样本 | 路径 | SHA256 |
|---|---|---|
| S21 加壳基线 | `dump/ChatServer.exe` | `32158cc4b5d1e1fd865f60302d5c3b626b8fe2fda9a86ed02059bc9ff7255412` |
| S21 解包 | `dump/unpacked_chatserver.exe` | `1b997fb0fb9b4ac3fb63371d6d87e4b0fe756b86295d3bf80c4517d0d122fa7c` |
| S20 解包对照 | `dump/s20_unpacked/ChatServerU.exe` | `91054ab2d857accf8bebf659179faadce4041f76741cdd494f4e904bc36dc41b` |
| 另一份 S21 解包（不是 S20） | `dump/ChatServerU.exe` | `75febfc5ec2322fc99f7a069bac027a4a5fc32a80371b1b4ba7f1ec9769059e8` |
| S20 原版 | `S20 取证材料（未随仓分发）/vm_output/ChatServer_Original_Probe_2026-07-20/Original/ChatServer.exe` | `ea6294971147a40afee432324ea9ad53a624b9c3f5fd95c97273b63cc6367bbb` |

`_ab_chatserver/orig/ChatServer.exe` 是 S21 基线的隔离副本。`dump/unpacked_ChatServer_test.exe` 与 S21 解包同哈希。`S21/_s21_re/dumps/ChatServer/process_2900/140000000.ChatServer.exe` 是另一份 S21 进程转储，不是旧季对照。★ 2026-11-04：MUPAK 一键端的 `MUS2026/SERVER/ChatServer/ChatServer.exe` 实测 SHA256 = `32158cc4…`（= 本表 S21 加壳基线本体），对该部署跑出的活体证据直接适用于本表全部样本口径。

S20/S21 业务主链已有同址同字节证据。C9 [代码区复算](evidence/chat-c9-20261029/text-comparison.json) 的共同前 172,279B 仅 RVA `29AA0..29AB1` 共 18B 不同，位于 OEP/CRT thunk；S21 dump 区段还多 3,849B（2,619B 非零），该尾段本轮未归类，不能推论整个节完全相同。历史原生节差额 1,001B 的 IAT/元数据/OEP 分类仅适用于原报告选定范围，不代表所有转储内容都一致。

2026-10-31 复测再进一步：`dump/ChatServerU.exe`（S21 二次解包）与 `dump/s20_unpacked/ChatServerU.exe` 的 `.text`（0x2A0F7B）**逐位相同**，`0x3C000/0x3DA00/0x3FA00/0x8AA00` 四数据区亦全同；差异只剩 .rdata 332B、.idata 72B 与 .boot/.reloc 尾段 ⇒ S20 与 S21 的 ChatServer 是**同一业务代码构建**，跨季功能面无差集（此前 18B 差属 S21 主解包的解包残差）。

业务区大函数归属（2026-10-31）：`0x14001BA80/22810/207F0/27FF0/1EEE0/1E560/24020/275D0` 等大体积无调用运算孤块属壳/混淆面，`140006B30` 是 GUI 对话框（IP 名单管理，双闸死路），均不承载聊天协议。

S12/S13 本体源码缺席，聊天中继分别在 DS 的 EDSprotocol/CSProtocol；S17/S18 没有可用脱壳业务代码，只有分发件和配置；S20 重写较旧并缺关键模块。上述材料用于职责/配置参照，不能合算为 S21 本体完成率。

外部参照实现（IGCN 近季反编译件 / OpenMU / 白熊副本）的功能面对照在 [多季对照/ChatServer-多季对比](多季对照/ChatServer-多季对比/)（2026-11-03），其差异账 CHAT-D01..D06 已折入[现状总账 §5.5](ChatServer_现状总账_2026-09-17.md)；S20 原版↔S21 原版↔两季重写的四列逐功能矩阵与 N-01..N-21 终值台账在 [多季对照/chat-multiseason-20261029](多季对照/chat-multiseason-20261029/ChatServer-四列功能矩阵与缺口台账_2026-10-29.md)（2026-10-29 取证、2026-11-06 合并版）。两处均为参照系/对照材料，不入 S21 本体完成率分母。

## 二、线路加密与尺寸

| 项 | 定案值/地址 |
|---|---|
| DESX | 单 DES + 前置白化；不是 EDE3，也不是纯 XOR keystream |
| DES 密钥 K | `65 F4 AC 3F 71 F2 7B CE` |
| W1 / W2 | `0C B0 66 CC EF 92 8C 5C` / `00×8` |
| 加/解密 | `C=DES_Enc_K(P XOR W1)`；`P=DES_Dec_K(C) XOR W1` |
| 已知向量 | `0011223344556677 → 923C89D7E3C0CD86`；旧双侧白化结果 `B78A581E9617A4CB` 为错误路径 |
| 初始化 | `14000F9C0`：装载 K/W1/W2 与 Xor32；Xor32 结构体偏移 `+99C`，表前缀 `AB 11 CD FE 18 23 C5 A3 CA 33 C1 CC 66 67 21 F3` |
| 收/发 wrapper | `14000F5E0` / `14000F6F0` |
| 分帧/客户端分派 | `140014870` / `14000B300`；C3 分支 `140014D25`；接收泵 `140015A60`（客户端 IOCP，按 9216B 剩余 headroom 重挂 WSARecv）· `140009C70`（上游，按 0x80000 剩余 headroom recv）；上游 dispatch `14000BF20`（仅 0x50/0xA0/0xA1，default 静默） |
| 块变换/输出 | `140019FD0` → DES `140019E60`；`1404C00F0` 是逐包输出暂存区，非预生成密钥流 |

原始伪码在 `ida_pseudo/ChatServer_pseudo/shard_000.json`（库外材料）；当前实现 `ChatDesx.cs` 和对应 KAT 为可复跑入口。

发方向令 L 为 wrapper 输入长度：密文长 `ceil(L/8)*8 = (L+7)&~7`，pad 为密文长减 L，pad 字节位于密文之后且不加密；内层 size 覆写 `FF` 后加密。C3 线上总长为 `2+密文长+1`。不能拿收方向公式判定发方向存在 off-by-one。

收方向 `a4=size-2/3`，要求 `(a4-1)%8==0`；解密密文部分后，重建长为 `(a4-pad)+1`（C3）/`+2`（C4），保留一尾字节，`>=2048` 拒绝；原版尾字节可能是陈旧内存，重写清零。重写另拒 `pad>7` 与重建长度小于头长的畸形帧。

2026-10-27 的 len9/len17（`L%8==1`）探针两侧发送/回声/投递八键相同，Notes 无单侧差异，长度算术已闭合。C3 真链已捕获。★ 2026-11-05 C4 活体探针（`build/chat-l14-20261104/RUN-NOTES.md` §九）：三种合成 C4 对原生实测——**DESX 解密+staging+dispatch 管线全通**（都到达 `[CSRoomJoinUser] Req Join`），但重建帧内容错位（RoomNumber 恒 8984 staging 残留），真票认证未成功；收方向 wrapper（`0x14000F5E0`：pad=输入区末字节、返回 a4−pad）与 C4 分支（输出落 `1404C00F0[2]`）已核对，差 semaphore 消费者的帧布局一层。⇒ **重写 `ChatDesx.TryUnwrap`/C4 认证腿从未对原版验证，重写模型与原生实测不符**——C4 认证腿的对拍不得写「= 原生」，真实客户端样本仍待。
★ **2026-11-06 全案订正（RUN-NOTES §十；上段「模型与实测不符」推论作废，现象归探针）**：三形态全灭系**探针内层构造错**——① 内层用了 C1 形（15B 带 `[3]` X 字节），C4 应配 **C2 形明文 `[szLo, head, room(2), ticket(10)]` 14B**（C1 的 `[3]` X 字节与 C2 的第三个头字节互抵，认证 handler `0x14000AC20` 的绝对偏移 `room@+4`/`ticket@+6` 才对两种形状同时成立）；② 内层未做 XOR32 链编码——`0x14000F7C0`→`0x140010470` 对**全部三种分支**做链解码（C1 `[3..Size-1]` / C2 `[4..Size-1]`，头字节不明码；key = 重写 `ChatProtocol.Xor32Key` 逐字节同），未编码的全 0 内层被解成密钥字节 ⇒ **"RoomNumber 恒 8984" = `Xor32Key[4..5] LE = 0x2318`**（非 staging 残留）。消费者层补齐：队列按值拷 **0x2010B 结构体**（生产者基址 `0x1404C24F0`：`src@+0`/`head@+2`/`frame@+3`/旗标@`+0x2008`/`+0x200C`），消费者线程 `0x1400165A0` 弹出后**无再布局**直通分派 `0x14000B300`。**修正形活体（对端 = MUPAK 原生 PID 17028 未重启）**：C2 形内层 + XOR32 链 + 0xFF 的 C4 真票 `Join Successfully [AuthIndex:87425024][Name:bot1]`、重放同票 `GetAuthIndex == false`（一次性）且两次解析逐字段一致；重写独立实例（60980）同 wire 两行解析**逐字节一致**（`rewrite_c4_ab/rewrite_ab_LOG_2026-11-06.txt`）。⇒ **重写 `ChatDesx.TryUnwrap`/C4 认证腿与原生同形（伪码+活体双证），C4 认证腿对拍可以写「= 原生」**；真实客户端样本仍待（并入 L-14②/L-19）。当前服务端出向不发 C3/C4，不能把测试/探针中的加密 helper 当作生产出向能力。

## 三、A0 建房失败与线上布局

处理函数 `14000B980`。逻辑请求为 32B：两名在 `3..12/13..22`，23 未用，四个 LE u16 在 24/26/28/30；无论失败与否均构造两份 44B 逻辑应答，两次发送独立执行。次帧交换人名与路由字段，Type 为 1，首帧为 0。

`14000B740` 对上游回程恒插 `E1`，**逻辑帧 44B，线上为 45B**：

| 字段 | 逻辑偏移 | wire 偏移 |
|---|---|---|
| 帧头 | `C1 2C A0` | `C1 2D E1 A0` |
| Result | 3 | 4 |
| Room u16 | 4..5 | 5..6 |
| Name / Friend（各10B） | 6 / 16 | 7 / 17 |
| 回显 u16 对 | 26 / 28 | 27 / 29 |
| Ticket DWORD | 32..35 | 33..36 |
| Type | 40 | 41 |
| 尾部残留区 | 41..43 | 42..44 |

票成功值 `((rand()%1000+1000)<<16)+slot`，slot 为 0..4999；失败哨兵 `FFFFFFFF`。房间、两票局部变量均初始化 0，导致以下非事务行为：

| 场景 | Room | 首帧 Result/Ticket | 次帧 Result/Ticket |
|---|---|---|---|
| 房满、票可用 | FFFF | 1 / 有效票 | 1 / 有效票 |
| 首票失败 | 已分配房 | 0 / FFFFFFFF | 1 / 00000000（次票未申请） |
| 任一名为空 | 0000 | 1 / 00000000 | 1 / 00000000 |
| 次票失败 | 已分配房 | 1 / 已撤销首票的原值 | 0 / FFFFFFFF |

房分配 `140013100/1400132A0`，票分配 `140006010/140006300`，撤票 `140006200`；原生房记录 188B、票记录 288B，均 5000 槽。原始 shard 字节取证 SHA256 为 `386d80735863dd2791b800d1e2135258cd3bf24f4492aa606a9ed5f4f4cedaca`（2026-10-24 快照）。

请求向量（Alice/Bob；四个 u16 为 0120/1/0121/1）：

```text
C1 20 A0 41 6C 69 63 65 00 00 00 00 00 42 6F 62 00 00 00 00 00 00 00 20 01 01 00 21 01 01 00
```

2026-10-28 活体：空名两帧、首票失败（两侧迭代 2500）、房满复合态（两侧迭代 5000）均捕获且语义字段相同；尾三字节原版 `F8 14 00`，重写零填充。房满复合态不等于“房满但票可用”已单独活体取证。★ **2026-11-06 次票失败样本到手（L-15 闭，`build/chat-l15-a0second/`）**：配方 = 2499×A0（槽 0..4997）+ 1×A1（`sub_14000BCB0` 一手伪码：房须已存在 + 邀名不在房内 ⇒ AuthAdd 恰 1 票，槽 4998；房不存在/重名都 0 票）→ 末发 A0 = 房 2499、首帧 `Type=0 Result=1 Ticket=99554183`（已撤销首票的原值）+ 次帧 `Type=1 Result=0 Ticket=FFFFFFFF` 同房，与上表“次票失败”行逐字段吻合；重写同配方 5001/5001 帧、同形态（票值随机高位掩码比对一致）。台架坑两条：A0 名字槽须满宽赋值（切片赋短缩帧 ⇒ 原生 `Protocol header error (Header: a0)`）、重写台架须 `--config`（缺省吃 bin 出厂 ini 撞 55980）。

A2 失败帧同构；原版 `[73..76]=FFFFFFFF`，并含指针/残留及六个小整数位 `[21][29][41][77][81][93]`；重写相关区清零。已登记接受，不再作为“一行待修”反复排期，六个位的语义不能凭字节差推定。

★ 2026-11-05 真链定案（A2 重邀，证据 `build/chat-l14-20261104/RUN-NOTES.md` §八）：A2 **不是上游帧**（上游 dispatch 只收 0x50/A0/A1），而是 0x04 聊天处理器（`14000A660`）的内生重邀——`memberCount(+4) < 2` 且离席槽空且该槽主名快照旗标（房记录 +180/+181，**join 时**置 1，快照入 +158/+169）==1 时，对快照名 `AuthAdd` 一张**带积压聊天文本（≤150B）**的票、发 44B A2 帧上游（E1 封），随即**旗标置 2 = 一次性**（幂等由 Chat 层保证，下游无须去重）。GS 把 A2 票转成 **0x83 type=2**（请求者/被邀者/重邀 = 0/1/2）；票被认证时 join 路径投递积压文本。0x3D 对离线好友在 EXDS 好友门即 `Result:0`（不建房、无 pending、客户端无帧）。

★ 2026-11-04 真机补证（MUPAK 原生全链）：EXDS 好友门放行后对 Chat 发**裸 A0**（无 0x50 前置），成功路径回程经 0xA0 重组为 52B 0x66 给 GS，GS 转换为客户端 36B `C3 24 83`：`[3..17]`=ChatServerAddress ini 串（MUPAK 实填 `192.168.200.100`）、`[18..19]`=房号、`[20..23]`=票、`[24]`=type（请求者 0/被邀 1）、`[25..34]`=好友名、`[35]`=结果；失败路径（好友门拒）这些域在原生是**栈垃圾**（活体：非 IP 串 + `type=0xAB`），重写清零属已登记差异。ChatServer 日志族活体同镜：`[Create Room]…Successfully [aAuthIndex:…][bAuthIndex:…]`、空房 10s `[RoomManager][DestroyRoom]`、票 30s `[Name:…] Auth not used.. Close..-1`，与 §四/§五 参数逐项吻合。

## 四、必须保留的原生语义

| 位置/职责 | 兼容约束 |
|---|---|
| `ForwardChatMessage` | 无条件覆写 `[3]`；C2/C4 上该位置是 head，只保证已测试特定腿，不泛化为标准长头字段兼容 |
| 限速 | 接入时开始窗口；先自增后 `>=N`，第 N 帧即拒，限速不升级永久 IP 惩罚 |
| AuthGet / TryJoin | 消费票发生在房号范围检查前；越界失败不能重放。不 AuthDel 不等于未消费 |
| 主名/A2 | 主名只在槽 state!=1 时写；先探槽1，state==2 不回落槽0；pending 1..150B。原生存不限/投递限，重写存时限，可观察结果等价 |
| 空闲/清扫 | 30s 空闲、10s 空房/票清扫；两者与 0x05 刷 tick 都只作用于**已认证**会话（`sub_1400171C0` 要求 state+4==2，唯一写点在 AC20 join 成功处 `14000AC20.c:51`）。请求路径不硬判票过期，保留 `[30,40)s` 窗口。空房按建房时间基准；重写 A2 重邀额外刷新 `LastActivityUtc`，join/leave 不刷新 |
| 接收积压 | 接收泵按剩余 headroom（客户端 `9216-已积压`、上游 `0x80000-已积压`）封顶重挂 recv；分帧器对不完整帧压缩残留并等待（`sub_140014870` return 1），**原版没有“积压过大断链”分支**，洪泛由 TCP 窗口反压。重写两腿同形封顶（2026-10-31，H-11）；解码器 2× 尺寸抛出仅为直接 Append 误用的兜底，socket 腿不可达 |
| 连接对象 | 0..9999，释放后 0x2710ms 隔离；满载直接关闭 |
| 断线 | 异常断线不发 type=1 退房广播；相关原生调用是死路径 |
| 上游溢出 | Type1/2 按原先是否积压分支，非单纯尺寸阈值；原生出向加密超限 Type1 在当前生产架构无对应生产者 |
| A0 日志 | create 在 AuthAdd 前；error-L1 在 Successfully 前；Successfully 无条件；首帧发送失败仍发次帧 |
| A1 日志 | 房未创建为 -1 并打 Max 行；房号>=5000 返回0，不打 Max 行；空名 AuthAdd 在 DSProtocol.cpp:157 行前；成功先发包后记日志 |
| 其他日志 | `[Name%s]` 无冒号；Join Successfully 的 Slot/UserCount 参数分别为会话号/成员槽；范围日志取发送者成员号；尺寸错误 Head 对长短头均读扫描缓冲+3 |
| IP 原生闸门 | ★★ 2026-11-05 终版订正（11-04 的「默认放行」订正与 11-05 的「槽分配」定位均系把 WSAAccept 条件函数 `_BOOL8` 返回当成 true=CF_ACCEPT 误读；契约是 0=CF_ACCEPT、1=CF_REJECT；活体连入+忙位 RPM+表重采三证，见 `build/chat-l14-20261104/RUN-NOTES.md` 11-05 节）：`fnCondition 140016130` = `ControlIPActive==1` 时调 `sub_140004620(表, inet_ntoa(对端IP))`——**未命中或印记(node+140)==0 → 返 1 = CF_REJECT；命中且印记非零 → counter(+96)++、tick(+136)=GetTickCount、返 0 = CF_ACCEPT**；`ControlIPActive≠1` → 恒 CF_ACCEPT **全放**（非 deny-all）。**原生 = 0x50 白名单门**：0x50（ip@+3、source@+19 双 16B 串，走 Chat→EXDS **外连腿**，fnCondition 管不到；`0x14000BF20`→`0x14000C010`→`0x140004930`）插表 `{ip, source, counter=1, tick, mark=1}`，节点已存在仅 counter++（**0x50 不恢复被清的印记**）；印记写者 = 0x50 插表（置1）+ 分帧器 `140014870` 未认证非法头错误路径（`sub_140004400` 清0 = 拉黑且不可逆，重启才解）+ GUI 封禁对话框 `140006B30`。counter = 放行计数（活体 10 = 0x50×2 + 放行×8 = 02:43-02:59 的 8 次 AddClient）；已认证（忙位≥2）非法头只打 `Protocol header error` 不拉黑 |
| 连接槽满 | accept 循环 `1400161A0` 内槽分配 `140016A90` 返回 -1 即 `closesocket`，**全程无日志**（该循环其余失败支都打 `[SocketManager]` 行）；-1 = 缓存忙计数 `n9999 ≥ 9999`（定时器泵 `1400087C0`→`140016E50` 周期重算）或隔离池 `14000C8B0`(10s)取不到且环形扫描全忙。2026-11-04 真机「层级 B 静默 RST」即此形态（见[现状总账 §5.1](ChatServer_现状总账_2026-09-17.md)）；重写此支记 `[ObjectManager] no free client slot` WARN，属加严日志。另 `1400158C0` 的 closesocket 失败支记日志但跳过 DelClient ⇒ 忙位泄漏候选源 |
| INI | 缺键用缺省；有键读前导十进制，非数值读0；代码/分发默认 MaxPacketPerSecond=5/10、DataServerPort=55960/55981。行首 `;` 与 `#` 均按注释跳过——Win32 原生只认 `;`，`#Key=Value` 在原生是名为 `#Key` 的键；因没有任何读取键以 `#` 开头，两口径对全部 20 键**无可观察差**，重写对 `#` 的容忍属已登记差异（N-16） |

重名按 Ordinal 大小写敏感，与原生 strcmp 一致；S20 重写的 IgnoreCase 不是真值。注册端口与监听端口均按原生 WORD 语义低 16 位截断；超域补告警，CLI `--port` 则严格校验 0..65535。

## 五、接受差异与运维约束

| 类别 | 当前约定 |
|---|---|
| 内存/安全加固 | 不复刻 OOB 读、指针/栈泄漏、跨房票、二次认证、socket/句柄泄漏、第11人覆写槽0。A0/A1 姓名 NUL 截断后清零，畸形尾区不回显 |
| 票回收 | 原生过期扫描不回收 AuthGet 后 state2 的已用未入房票；重写 RoomMissing/RoomFull/DuplicateName 即时清票，其余非活动过期票在清扫泵静默回收，房销毁也清关联票。均保留不可重放语义 |
| 非法 A1 房号 | >=5000 只到日志/拒绝层，不按原生越界读结果发可用票，不回帧 |
| 准入形态 | 原版 WSAAccept 条件拒绝，重写 accept 后关闭；TCP握手形态不同。CaptureOnly 跳过白名单且不提供聊天业务。★★ 2026-11-05 终版（11-04 行作废）：**重写的 0x50 白名单制与原生同形**——原生就是 0x50 白名单门（§四），0x50 生产者 = 原生 EXDS 在 Chat→EXDS 外连腿上按聊天请求发放；混跑重写 Chat + 原生 GS/EXDS 无须放宽开关。唯一有意差异：`ControlIPActive≠1` 时原生**全放**、重写**拒全**（加固，防「习惯性写 0」回滚变成全开服务）；要复刻原生形态须显式开 `ControlIpDisabledAllowsAll=1`。`ControlIpFallbackAllow` 默认关；IP连接上限默认不强制 |
| 非原生开关 | `ControlIpDisabledAllowsAll=1` 在原生门关闭时放行（含 `ControlIPActive` 为0/2/-1等）；`ControlIpFallbackAllow` 默认关；IP连接上限默认不强制。开启放宽须看启动告警 |
| 心跳 | 2026-10-31 订正：0x05 与 30s 回收原生都只认已认证会话，旧档「未认证05原生也刷tick、重写不刷」系误读（A610 先过 `sub_1400171C0`），重写与原生**同语义**。真差异在 tick 初值：原生会话 tick 从 0 起算，认证后 ~1s 内无 0x05 即被 1s 定时器 `1400067C0` 关闭；重写 `LastKeepAliveUtc` 按会话创建时刻起算给满 30s（宽松向，已接受） |
| 传输架构 | .NET async单写泵、TCP_NODELAY、接收腿按原生 headroom 封顶（2026-10-31 起，见 §四 接收积压）；上游待发满 0x80000 断链保护、端口占用fail-fast。原生0x800队满静默丢缺陷不复刻 |
| 回程调试 | `WrapDataServerResponses=0` 少E1、比原生少1B，启动WARN；不能作为正常兼容配置 |
| 日志 | 主LOG默认legacy `HH:mm:ss + 正文 + CRLF`，自造运维文案用ASCII；MESSAGE_LOG四行块按Latin1保留字节。运行日志含必要扩展行，不能全量逐行diff |
| 死日志/GUI | BANNED_IP原生因注册counter<2与写点a2<2双闸不可达；重写不建。Save IPS是假成功死路。GUI/授权弹窗不复刻，两许可键只观测 |
| 状态 | 正常状态字段以 `ChatServerHost.WriteStatus` 为准，含 `controlIpActiveRaw`，state=running/degraded/stopped；fatal为exited的7键变体并镜像status.fatal.json。含 `rooms[]`（房号/槽名/主名状态/最后活动）与 `licenseKeys`。写盘失败、回填改名失败属于最佳努力边界。2026-10-31（低-8）：connections/ipAccess/rooms 三段按内容版本缓存、payload 字节不变即跳过写盘，`updatedUtc`＝最近一次内容变化（未变时不刷新），三段以紧凑 JSON 拼接、其余骨架保持缩进 |
| 崩溃 | 类型0x50（ScanMemory+IndirectlyReferencedMemory），原生filter+AppDomain去重兜底，成功返EXCEPTION_EXECUTE_HANDLER；文件位于runtime/dumps，文件名不复刻原生 |
| 跨服务 | GS66/74从原生26/32B扩至58/48B，经EXDS发送50；混用原生/重写可能失去客户端准入，见XSV-35/EX-04 |

## 六、捕获与复现

| 证据 | 路径/口径 |
|---|---|
| 09-17 原始 A/B | [A-B活体对拍_2026-09-17](A-B活体对拍_2026-09-17/)：两侧各30键 |
| 10-23 C3 | `_ab_chatserver/probe_{original,rewrite}_2026-10-23_final.json`：35键；C3请求/回声/投递相同 |
| DESX len9/17 | `_ab_chatserver/probe_desx_{original,rewrite}_2026-10-27.json`：八键发送/回声/投递相同 |
| A0 活体 | `_ab_chatserver/probe_a0_{original,rewrite}_2026-10-28.json`：6000次，首失败2500、房满5000、次票失败未达 |
| C8 扩展 A/B | `_ab_chatserver/probe_{original,rewrite}_2026-10-29.json`：各52键，37同/15差；C9复算见 [汇总](evidence/chat-c9-20261029/ab-existing-summary.json) |
| C9 原生边界 | [fnCondition](evidence/chat-c9-20261029/native-fnCondition.c)、[配置装载](evidence/chat-c9-20261029/native-config-loader.c)；修复前后实测映射见 [统一总账](ChatServer_现状总账_2026-09-17.md)（逐轮原文在 git 历史）。⚠ fnCondition 的极性摘录已于 2026-11-05 终版订正（§四；11-04 的中间版订正本身系误读，也作废），该 C 文件本体不动，极性以 §四 为准 |
| 11-04 真机三跳 | `build/chat-l14-20261104/RUN-NOTES.md`：MUPAK 原生全栈（ChatServer.exe = S21 基线 `32158cc4…` 本体）+ bot 替身客户端；GS→EXDS→Chat 建房/双票/0x83 凭证域/双清扫泵活体、fnCondition 活体 RPM、层级 B 静默 RST 现象与全部帧捕获/复跑脚本 |

`_ab_chatserver/` 部分捕获未入库，引用时需说明可用范围；摘要不代替原始捕获。原版活体复跑在仓库根目录、隔离60xxx端口执行：

```powershell
$rew = 'S21-ChatServer/src/bin/Release/net8.0/win-x64/ChatServer.Rewrite.exe'
& $rew --probe-original --data-port 60981 --join-port 60970 --target-port 60980 `
  --timeout-seconds 300 --target-exe '_ab_chatserver/orig/ChatServer.exe' `
  --output '_ab_chatserver/probe_original.json'
& $rew --probe-original --data-port 60981 --join-port 60970 --target-port 60980 `
  --timeout-seconds 300 --target-exe $rew `
  --target-arguments '--config "E:\MU单机\S20S21服务端逆向\_ab_chatserver\rewrite\ChatServer.ini" --port 60980' `
  --output '_ab_chatserver/probe_rewrite.json'
```

A0 比较使用wire偏移，并屏蔽随机票与已登记残留区；必须同时核对两帧、Type、路由字段、票消费/撤销及触发迭代。原始字节不相同不得笼统写BYTE-IDENTICAL，静态、模拟、原版活体与真实客户端分层报告。
