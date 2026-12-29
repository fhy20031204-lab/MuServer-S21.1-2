# ChatServer 四列功能矩阵 + 未登记缺口台账（2026-10-29 快照 · 合并版）

> ★ **2026-11-06 整理合并**：本册由原 `A-多赛季功能矩阵.md`（33 行 × 4 列矩阵 + P0..P3 差距清单）与 `B-现况复核与未登记缺口.md`（N-01..N-21 台账）**手工合并压缩**而成；两册原文在 git 历史。合并时逐项复核：**全部差距/缺口均已收口**，故按"已修即终值"口径压缩——S21 侧每条保留一行终值（缺口一句话 + 落点 + 复验锚点），过程性章节（原 B §1 数字漂移考古、§2 逐条复核、§4 证据不足清单、§6 复跑命令）退役，活值以[现状总账](../../ChatServer_现状总账_2026-09-17.md)为准。
> 快照口径：矩阵锚点行号对 **2026-10-29 树**（20 文件 / 9,225 全行）；快照后的语义订正见横幅与总账。配套机读 `B-缺口台账.tsv`（N 台账原始行）与 `tools/`（diff_text / scan_strings / locate_literal + .out.json，可复跑）原地保留。

## 终值横幅（合并时点 2026-11-05/06 口径）

1. **矩阵 132 格全部带锚点**；两季原版 `.text` 逐位相同 ⇒ 多季对比收敛为「原版 vs 重写」单轴（公理 A1，§一）。
2. **P0..P3 差距清单 27 条处置终值**：S21 侧 P1-05 / P3-02 已闭合（`ChatServerHost.cs` / `ChatServerOptions.cs:137-138` / `GapRegressionSelfTest.VerifyControlIpGateSemantics`、`VerifyConfigurationSurfaceParity`）；P2-06 / P2-10 / P3-01 / P3-09 / P3-10 / P3-11 登记为已接受差异（手册 §五 / 总账 §5.3）。**S20 重写侧 13 条维持原判不排期**（S20 只作对比参考，见仓 README），清单见 §四.2。
3. **N-01..N-21 全部收口**（2026-11-04 复验）：17 条以 `N-xx` 注释落码 + 台架用例锁定，N-05/N-06 文档口径随 11-04 整理落账，N-16 登记[手册 §五](../../ChatServer_协议与取证手册.md)。逐条终值表见 §五。
4. **11-05 终版订正**：P1-05 / F-09 / C-04 的原生侧「`ControlIPActive≠1` = deny-all」**系 WSAAccept 条件函数返回值极性误读**（契约 0=CF_ACCEPT、1=CF_REJECT）。原生终版语义：`==1` = 0x50 白名单门（未命中或印记 0 → 拒；放行支 counter++/盖时戳）、`≠1` = **全放**。重写 `≠1` 拒全 = 有意加固（`ControlIpDisabledAllowsAll=1` 复刻原生形态），行为不变、登记口径改。证据 `build/chat-l14-20261104/RUN-NOTES.md` 11-05 节；详见手册 §四/§五 与总账 §5.2/§5.4。

---

## §一 公理 A1：两季原版是同一程序（原 A §0，压缩保留）

| 项 | 实测（2026-10-29，`tools/diff_text.py`，pefile+RVA 映射） |
|---|---|
| 五件哈希（SHA256 前16） | S21 加壳 `32158CC4B5D1E1FD` / S21 解包 `1B997FB0FB9B4AC3` / 另一 S21 解包 `75FEBFC5EC2322FC` / S20 解包 `91054AB2D857ACCF` / S20 原版 `EA6294971147A40A` |
| S21U vs S20U `.text`（RVA 0x1000，172,279 B） | 差异 18 B，唯一区间 `0x140029AA0`（S21U=`E9CEC5AC00…` jmp 伪影） |
| S21A vs S20U `.text` | **0 B 差异**（SHA16 两侧均 `C080F0E0746C9078`）⇒ 18 B 是解包伪影 |
| 42 个功能函数逐函数 SHA（22,688 B） | **42/42 全 0 差**（S21U↔S20U 且 S21A↔S20U） |
| 38 条业务串计数 | 逐条相等（`30 second checked` 1/1/1、`room out of range` 6/6/6、`ChatServerInfo` 10/10/10 等） |
| `MaxIpConnection` / `CustomerName` / `PACKET_LOG` | 五件二进制全 0 命中 ⇒ 均非原生键/面（P3-09 口径） |
| 导入面（150 个） | 无 `MultiByteToWideChar*`（纯 ANSI 字节直通）；`GetPrivateProfileStringA/IntA` 各 1、无 `WritePrivateProfile*`；`WSAAccept`/`inet_ntoa` 在；`MiniDumpWriteDump`+`SetUnhandledExceptionFilter` 在 |

**结论（公理 A1）**：S20 原版与 S21 原版的聊天业务面是**同一份程序**——矩阵中"S20原版 / S21原版"两列在业务行上必然同值；真正有信息量的两轴是 **原版 vs 重写** 与 **S20重写 vs S21重写**。2026-10-31 复测再进一步（手册 §一）：`ChatServerU.exe` × `s20_unpacked/ChatServerU.exe` 的 `.text`（0x2A0F7B）**逐位相同**、四个数据区全同 ⇒ 跨季功能面无差集。

## §二 状态符号

| 符号 | 含义 |
|---|---|
| ✅ | 行为/字节与原生一致（或等价），有锚点 |
| 🟡 | 有差：方向、取值、面或语义存在可指出的偏离 |
| ❌ | 缺：该季该形态完全没有 |
| ➖ | 本季不存在 |
| ❓ | 证据不足（写明缺什么） |

锚点约定：`0x1400xxxxx` = S21U/S20U 同址函数；`源:行` = 重写源码行号（对 10-29 树）；`sha` = 逐字节复算。

## §三 功能矩阵（33 行 × 4 列，原 A §2 全文保留）

### A. 客户端准入面（head）

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 1 | head `0x00` 认证 | ✅ `0x14000B300` case 0 → `0x14000AC20`；读 roomId=+4、票面 +6 十字节 Xor3、`atoi`、5000 槽 AuthGet | ✅ 同址同字节（sha 0 差） | ✅ `ChatProtocol.cs:181-195` + `ChatServerHost.cs:460-499`；**仅 ShortPlain**（`longHeader` 不受理，见 #13） | ✅ `ChatProtocol.cs:189-222`（`IsAuthenticationFrame` 收 C1/C2）+ `ChatServerHost.cs:997-1085` |
| 2 | head `0x01` | ✅ `0x14000B300` 静默（不 log、不关） | ✅ 同 | ✅ `ChatServerHost.cs:445-448` 静默 | ✅ `ChatServerHost.cs:960-964` 静默 |
| 3 | head `0x02` | ✅ 同 `0x01` | ✅ 同 | ✅ 同 | ✅ 同 |
| 4 | head `0x03` | ✅ **走 default**：`0x14000B300` 无 0x03 case → `[PacketNormalUnk]` 双行 + 会话保持 | ✅ 同 | 🟡 **静默吞**（`ChatServerHost.cs:447` 与 0x01/0x02 同列），不产生原生双行 | ✅ `ChatServerHost.cs:980-993` default 覆盖 0x03，双行落地 |
| 5 | head `0x04` 聊天 / A2 重邀 | ✅ `0x14000A660`：无条件 `a1[3]=senderIndex`、10 槽广播、`#4/#5` 发票、MESSAGE_LOG 四行 | ✅ 同 | 🟡 `ChatServerHost.cs:501-545`：**先校验 `Raw[4]+5 <= len` 否则抛 `InvalidDataException`（断线）**，`ChatProtocol.cs:241-254`；A2 只走一个分支（`ChatRoomRegistry.cs:131-157` 要求 `Members.Count<2`） | ✅ `ChatProtocol.cs:281-308`（`[3]` 无条件、返回 `null` 保连接）+ `ChatServerHost.cs:1087-1166`（`#4/#5` 两腿、payload 夹紧、异常不踢） |
| 6 | head `0x05` 保活 | ✅ `0x14000A610`：写 `client+64 = GetTickCount()` | ✅ 同 | ✅ `ChatServerHost.cs:452-454`（但无 30s 回收消费它，见 #22） | ✅ `ChatServerHost.cs:968-979`（仅已认证才刷 `LastKeepAliveUtc`） |
| 7 | head default / 未知 | ✅ `0x14000B300` else 分支：`sub_140017240(1,"[PacketNormalUnk][Head:%X]")` + `[PacketInfo][0:%X]…[20:%X]`（21 参），**会话保持**；两行最终都落主 LOG（`0x1400139A0` 内 `C370(&ctx,0,..)` 槽位实参恒 0） | ✅ 同 | 🟡 `ChatServerHost.cs:455-456` **抛 `InvalidDataException` → 关连接 + 撤 IP**（`ChatServerHost.cs:214-222`），与原生"保持"相反 | ✅ `ChatServerHost.cs:989-992` 双 WARN，21 字节 hex，不关 |

### B. 上游（DataServer）准入面

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 8 | 上游 `0x50` IP 授权 | ✅ `0x14000BF20` case 80 → `0x14000C010` → `0x140004930(ip@+3, source@+19)` | ✅ 同 | ✅ 解析 `ChatProtocol.cs:71-93`，落 `IpAccessManager.Allow`（`ChatServerHost.cs:341-352`） | ✅ `ChatServerHost.cs:756-769`，且带"allow 只能恢复已有条目/revoke 后不可复活"（`IpAccessManager.cs:36-64`） |
| 9 | 上游 `0xA0` 建房 | ✅ `0x14000B980`：`CreateRoom` + 两条 44B 应答（`0x14000B740` 调两次，**无条件**） | ✅ 同 | 🟡 `ChatServerHost.cs:366-387`：两帧在同一 `try` 内，**首帧抛错则第二帧不发且回滚销房**（原生照发、不销房） | ✅ `ChatServerHost.cs:777-824`：`NATIVE-QUIRK` 双发 + 房满 `-1` + `Successfully` 无条件 |
| 10 | 上游 `0xA1` 邀请 | ✅ `0x14000BCB0`：一条应答 + `%s %d` 尾参 = `DSProtocol.cpp` 路径 + 行号 157/164/172；房无效并入 `Max Invitation req` | ✅ 同 | 🟡 `ChatServerHost.cs:389-410`：一条应答（对）+ **失败只打 `[DataServer] unsupported head` 或冒泡，不产 4 条原生文案**；发送失败**撤销票据**（原生保留到期） | ✅ `ChatServerHost.cs:826-898`：4 条原生文案逐字 + 尾参路径/行号 |
| 11 | 上游 default | ✅ `0x14000BF20` 无 default 分支 → 静默 return（**零日志**） | ✅ 同 | 🟡 `ChatServerHost.cs:418` 打 `[DataServer] unsupported head=0x..`（加严日志，方向安全） | 🟡 `ChatServerHost.cs:912` 同上（总账登记为"加严日志"，实测成立） |

### C. 分帧

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 12 | C1（短明文） | ✅ `0x140014870`：size=`[1]`、head=`[2]`；`size<3` → `[SocketManager] [1] Protocol size error` 且 **return 1 保持**；`size>9216` → `[2]` 且 **return 0 关闭** | ✅ 同 | ✅ 分帧由 `Common/Protocol/MuPacketStreamDecoder` 完成（共享件）；**不区分 [1]/[2] 文案**、不产 9216 上限行 | ✅ `ChatServerHost.cs:426-460`+`577-582` 两条 `[1]/[2]` 逐字（`Header:{x}` 小写 hex；`Head:{x}` 短头取 `+2`、长头取 `+3`，`ChatPacketStreamDecoder.cs:180-182`） |
| 13 | C2（长明文） | ✅ 同函数：size=2B 大端 `[1..2]`、head=`[3]`；`0x14000AC20` 按**绝对偏移**读 roomId/token，故 C2 形态的 0x00 照样认证 | ✅ 同 | 🟡 能分帧，但 `ChatProtocol.cs:185` 强制 `ShortPlain` → **C2 形态的 0x00 被拒**（`TryReadAuthentication` 返回 false → `InvalidDataException` → 关链+撤 IP） | ✅ `ChatProtocol.cs:189-222` 收 `ShortPlain or LongPlain`，绝对偏移（注释标 CHAT2-H-04） |
| 14 | C3（短加密） | ✅ `0x140014870`：`F5E0(dst=keystream+1, src=+2, len=size-2)` → `Size=v4+1`，`0xC1`↔`size=v4+1`，经 `0x14000F180`（2048 闸）+`0x14000F7C0` 后入派发队列 | ✅ 同 | ❌ **无 DESX 层**（`S20-ChatServer/src` 无 `ChatDesx.cs`）；C3 帧被 `MuPacketStreamDecoder` 切出后直接过 `ChatProtocol.DecryptClientTransport`（对密文做 Xor32）→ head 字节成随机值 → 落 default → **断线 + 撤 IP** | ✅ `ChatDesx.cs:151-227`（`(bodyLength-1)%8`、`decryptedLength=bodyLength-pad`、`newSize=+1`、`>=2048` 拒）+ `ChatServerHost.cs:526-543` |
| 15 | C4（长加密） | ✅ 同函数：`len=size-3`、`Size=v5+2`、`0xC2`+2B size | ✅ 同 | ❌ 同 C3（无 DESX） | ✅ `ChatDesx.cs:186-206`（`newSize=+2`）。**真包未取**（总账 L-13，我未跑活体）→ 自测级 |

### D. 加密

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 16 | DESX **收**方向长度算术 | ✅ `0x14000F5E0` 伪码逐字：`v7=a4-1; if((a4-1)%8) v7=8*(v7/8)+8;` → 即 `ceil((a4-1)/8)*8`，**返回 `a4 - pad`**（pad 取密文末字节） | ✅ 同 | ❌ 无实现（无 DESX） | ✅ `ChatDesx.cs:168-172`（`(bodyLength-1)%8 != 0` → false）、`:174-184`（`padCount=raw[末]`、`decryptedLength=bodyLength-padCount`） |
| 17 | DESX **发**方向长度算术 | ✅ `0x14000F6F0`：`v7=a4; if(a4%8) v7=8*(a4/8)+8`（=`ceil(a4/8)*8`），**pad 字节写 `[a2+v7]` 未加密**，**返回 `v7+1`** | ✅ 同 | ❌ 无实现 | ✅ `ChatDesx.cs:98-100`（`paddedLength=(len+7)&~7`）、`:142`（`result[^1]=padCount` 明文写尾）；与 `F6F0` 逐式相同 |
| 18 | Xor32（表 + 链式） | ✅ `0x14000F9C0` 逐字节写 `+2460`（0x99C）32B 表；`0x14000F7C0`→`0x140010470`：`buf[i]^=tbl[i%32+2460]^buf[i-1]`，i 从 `Size-1` 降序到头部长度 | ✅ 同 | ✅ `ChatProtocol.cs:11-17`（表逐字节相同）+`:323-330`（逆序链式）。**但无 C3/C4 前置解密**，对密文套用（见 #14） | ✅ `ChatProtocol.cs:368-384`；`ChatDesx.cs:151-227` 先解 DESX 再走 Xor32 |

### E. 房间 / 票据 / 席位

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 19 | 房间表 5000 / 10 人上限 / 连接槽域 | ✅ 房 5000（`0x140012BD0` 上限判定走 `+4` 计数）；`<=10` 判据 → **第 11 人静默覆写槽 0**，第 12 人才打 `UserCount Overflow [11/10]`（`0x140012BD0`）；连接槽 `0x140016A90`：`n9999>=9999` 拒 + `sub_14000C8B0(…,0x2710)` 10s 隔离池 + 环形扫描 0..9999；满载 −1 直接 `closesocket`（`0x1400161A0`） | ✅ 同 | 🟡 `MaximumRooms=5000`✓（`ChatRoomRegistry.cs:28`）、`MaximumMembersPerRoom=10`✅（`:29`）、`:290-293` 满即抛；**但**：① 无 0..9999 槽池/无 10s 隔离（`ChatServerHost.cs:23,193` `Interlocked.Increment(_nextClientId)` 从 −1 起无限增长、**永不复用**）；② 第 11 人直接拒（不覆写槽 0，属修正） | ✅ `ChatServerHost.cs:15`（`MaximumClients=9999`）`:260-296`（0..9999 + `SlotReuseIsolation=10s` + 全隔离时回落最小空槽，与原生池+环形兜底同构）、`:360-365`（表满拒）、`:380-388`（−1 拒）；10 人即拒 + `UserCount Overflow[10/10]`（`ChatRoomRegistry.cs:404-411`，原生 `[11/10]`，早一次准入=登记为有意差异） |
| 20 | 认证与重邀（票据 / A2 / 槽态） | ✅ `0x140006010` AuthAdd：`authKey=((rand()%1000+1000)<<16)+slot`、`+24=GetTickCount`、`+284=len`、`+28=payload`；`0x140006370` AuthGet：扫 5000 槽找 state==1&&key 匹配 → 置 2、**不判过期**；`0x14000A660` 重邀：槽 1 先探（`slot1<0 && state1==1` → `#4`，写 `state1=2`），`else if slot0<0 && state0==1` → `#5`（**槽 1 空但 state1==2 时不回落**）；`0x140012BD0` 主名快照仅 `state!=1` 时写 | ✅ 同 | 🟡 `ChatRoomRegistry.cs:301-311` 令牌公式 ✓；`:159-198` TryJoin ✓（token 复用/过期/跨房/重名各判）；`:121-157` 重邀：**要求 `Members.Count<2`**（原生按槽空+槽态判，不看总人数）、**无"槽 1 已用不回落"两段式**、`:137-144` 直接按"槽 1 空→1，否则槽 0"回落 → 与原生 `#4/#5` 分支条件不等价；`:188-192` 主名快照**无条件覆盖**（原生仅 `state!=1`） | ✅ `ChatRoomRegistry.cs:275-333`（槽 1 先探、`PrimaryStates[1]==1`、`state=2` 不回落、主名 `:444-447` 仅 `state!=1` 写）；`ChatServerHost.cs:1022-1031` 先打票面原文再 `atoi`（原生顺序） |
| 21 | pending 离线消息 1..150B | ✅ 暂存侧 `0x140006010` 收 `Size`（字节，0..255）无下限；**投递侧** `0x14000AC20`：`if (v4 >= 0 && (unsigned __int8)Size-1 <= 149)` 才把 `+28` 拷到 client `+69`/`+325`/`+326`，1s 泵 `0x1400067C0` 组 `C1 len 04 [3]=sender [4]=len` 发出后清 `+68` | ✅ 同 | 🟡 `ChatServerHost.cs:491-498` 收到即投递（`JoinResult.PendingChat`），**无 1..150 门**；`ChatRoomRegistry.cs:152-153` 任意长度都塞进票据 | ✅ `ChatRoomRegistry.cs:327-330` 存侧即限 `>0 and <=150`；`ChatProtocol.cs:310-325` 组帧；`ChatServerHost.cs:711-717` 1s 泵投递（与原生"1s 泵 + 清标志"同构）。**语义差**：原生"存不限、投递限"，重写"存即限"——可观察结果相同，票据内部载荷不同（登记 P2-06） |
| 22 | 超时：30s 空闲 / 空房 10s / 票据 30s | ✅ 定时器：`0x140009540` `SetTimer(0x65,1000ms)` / `SetTimer(0x67,10000ms)`；`0x1400087C0` WM_TIMER 101 → `0x1400067C0`（`GetTickCount-+64 > 0x7530` → `"30 second checked. close handle : %d"` + `0x140016EC0`）；103 → `0x140013550`（空房）+ `0x140006490`（5000 槽 `state==1 && now-issued>0x7530` → 清槽 + `"[Name:%s] Auth not used.. Close..%d (AuthKey:%d)"`） | ✅ 同 | 🟡 `ChatServerHost.cs:325-339` 只有一个 5s 泵 → `CleanupExpired`；`ChatRoomRegistry.cs:243-252` 空房判据 = **`CreatedUtc < now-30s`（建房后 30s）** 而非原生"最后活动 10s"；`:318` 票据 30s ✓；**无 30s 空闲回收**（`ClientSession.cs` 无 keepalive 时间戳消费方） | ✅ `ChatServerHost.cs:632-673` 10s 泵（空房+票据）/`:675-746` 1s 泵（`LastKeepAliveUtc` 30s → `"30 second checked. close handle : {id}"` + `Dispose`）；`ChatRoomRegistry.cs:575` 空房判据 = `LastActivityUtc < now-10s` ✓；`:650` 票据 `+30s` ✓；票面过期日志 `:566` 逐字 |
| 23 | IP 准入 / `ControlIPActive` | ✅ `0x140016130` WSAAccept 条件函数：**`if (ControlIPActive==1)` 且 IP 在允许表 → true；否则 false（CF_REJECT）**；`0x1400161A0` accept 线程落 `inet_ntoa` + 槽分配；撤权 `0x140004400` 只在 `0x140014870` 的**未认证**无效头分支；ini 默认 1（`0x140009540`） | ✅ 同 | 🟡 `ChatServerHost.cs:176-190`：`ControlIpActive && ipCount>MaxIpConnection` 才拒 → **默认 `MaxIpConnection=20` 立刻生效**（原生不读该键，见 #25）；**任一 `InvalidDataException` 都撤 IP**（`:214-222`），认证后也撤（原生仅未认证）；无 `allow`/`clear` 运维面（`IpAccessManager.cs` 只有 Allow/IsAllowed/Revoke/Snapshot） | ✅ `ChatServerHost.cs:341-354`（`ControlIpActive` 拒 + `ControlIPFallbackAllow` 逃逸闸）+`:368-374`（`EnforceIpConnectionLimit` 默认关，与"原生不读 `MaxIpConnection`"对齐）；撤 IP 仅未认证（`:444-460`）；运维 `allow/revoke/clear/clear-all`（`:1274-1374`）。🟡 **`ControlIPActive=0` 语义**：见 P1-05（★ 11-05 终版：原生 ≠1 是全放，重写拒全系有意加固） |

### F. 日志 / 配置 / 运维 / 其它

| # | 功能点 | S20原版 | S21原版 | S20重写 | S21重写 |
|---|---|---|---|---|---|
| 24 | 日志族：主 LOG / MESSAGE_LOG / PACKET_LOG / BANNED_IP | ✅ `0x140013930` 注册三槽：`C140(ctx,1,"LOG")`、`(2,"MESSAGE_LOG")`、`(3,"BANNED_IP")`；但 `0x14000C140` 闸 `counter<2` → **第三槽注册失败**，且唯一 `slot=2` 写点（`0x140006B30` 的 `C370(&ctx,2,"*%s")`，GUI 对话框 0x81）又被 `C370` 的 `a2 < count(=2)` 再挡 → **BANNED_IP 双死路**；写格式 `0x14000C370` = `"%02d:%02d:%02d %s\r\n"` 到 `.\%s\%04d-%02d-%02d.txt`；主 LOG 与 MESSAGE_LOG 都带 `HH:MM:SS` 前缀；MESSAGE_LOG 四行块由 `0x14000A660` 直接 `C370(slot=1)`（INIT / `[USER_LIST][0:%s]…[9:%s]` / `[Name:%s][Room:%d][MSG:%s]` / END）；**无 PACKET_LOG 字符串** | ✅ 同 | 🟡 `ServerLog.cs:30-31` = `HH:mm:ss.fff [INFO] msg`（**毫秒+级别标签**，非原生）；`:17-19` **PACKET_LOG 目录无条件创建**（原生无此面）；**无 MESSAGE_LOG 类**（`S20-ChatServer/src` 无 `MessageLog.cs`）→ 聊天文本只进主 LOG `ChatServerHost.cs:518` | ✅ `ServerLog.cs:73-75`（`LegacyLogFormat=1` → `HH:mm:ss msg`，默认 true 见 `ChatServerOptions.cs:39`）、`:180` `NewLine="\r\n"`、`:33` Latin1；`MessageLog.cs:42-49` 四行逐字、`:65` 行前缀、`:132` Latin1；`PACKET_LOG` 仅 `EnablePacketLog=1` 创建（`:39-42`）；**BANNED_IP 不建**（`GapRegressionSelfTest.cs:149-154` 反向断言） |
| 25 | ini 键 | ✅ `0x140009540` 读 **10 键**（8 业务 + 2 许可）：`DataServerAddress`/`DataServerPort`(55960)/`JoinServerAddress`/`JoinServerPort`(55970)/`ChatServerPort`(55906)/`ChatServerPortTCP`(55980)/`MaxPacketPerSecond`(5)/`ControlIPActive`(1) + `EuropeLicenseServer`(0)/`NewLicenseServer`(0)；段名 `ChatServerInfo`，文件 `.\ChatServer.ini`；`GetPrivateProfileIntA` 语义（前导十进制、非数值=0、不钳位） | ✅ 同 | 🟡 `ChatServerOptions.cs:20-41` **13 键**（含幽灵键 `ChatServerAddress`，`S20-ChatServer/src/ChatServer.ini` 有写、代码不读）；`IniDocument.cs:47-48` 非数值→**回落默认**（原生=0）；`:32-33` `Math.Clamp` **钳位**（原生不钳）；无 BOM/UTF-16/引号/行尾注释处理 | ✅ `ChatServerOptions.cs:9-13` 原生 8 键清单 + `:85-105` 共 **17 键**（8 原生 + 9 自有）；`IniDocument.cs:47-77` UTF-8 BOM/UTF-16LE/BE、`:84-105` 剥引号+行尾 `;`、`:131` 前导十进制、非数值=0；`:79-83`/`:103` 越界不钳位只 WARN、`&0xFF` 截断；🟡 **缺 2 个原生许可键**（`EuropeLicenseServer`/`NewLicenseServer` 二进制确有读取，见 P3-02 → 已闭合） |
| 26 | status.json / 运维面 | ➖ 原生无（等价面是 Windows GUI：标题栏 `[MuDevs:%s] ChatServer (Room:…,User:…,Auth:…) [%s]`、`IPAddr:%s \| HWID:%s \| ConetCnt:%d \| Status:%d \| Tick:%d` 列表、菜单 0x68/0x69/0x6E） | ➖ 同 | 🟡 `ChatServerHost.cs:622-660` **14 键**（无 `rooms[]`、无 `degradedPumps`、无 `connections[]`、无 `ipAccess[]`），无 `ip-control.request`/`stop.request` | ✅ `ChatServerHost.cs:1409-1452` **20 键**（state/degradedPumps{idle,cleanup}/pid/port/clients/clientTasks/connections[]/captureOnly/serviceWarning/ipAccess[]/upstreamEnabled/dataServerConnected/joinServerConnected/allowedIpCount/roomCount/pendingGrantCount/activeGrantCount/rooms[]/statusWriteFailures/updatedUtc）；原子写 `:1459-1463`；5 tick 节流 `:701-706`；`ip-control.request` `:1274-1374` |
| 27 | 崩溃转储 | ✅ `TopLevelExceptionFilter`(`0x14000CCF0`)：文件名 **`"%d-%d-%d_%dh%dm%ds.dmp"`**（`GetLocalTime`）写**当前目录**，型别 `MiniDumpWithIndirectlyReferencedMemory\|MiniDumpScanMemory`（0x40\|0x10=0x50），成功 `return 1`（=EXCEPTION_EXECUTE_HANDLER）/失败 `return 0` | ✅ 同 | ❌ 无 `CrashDump`（`S20-ChatServer/src` 无该文件，无 `MiniDumpWriteDump` 声明） | 🟡 `CrashDump.cs:16-17` 型别 0x50 ✓、`:97` `MiniDumpWriteDump` ✓、`:48` `SetUnhandledExceptionFilter` ✓；**文件名 `ChatServer-{yyyyMMdd-HHmmss-fffffff}-{pid}.dmp`（`:77`）与原生 `%d-%d-%d_%dh%dm%ds.dmp` 不同**，且落 `runtime/dumps/` 非 CWD（登记 P3-01 接受） |
| 28 | 上游发送腿 / 溢出 | ✅ 发送 `0x140009FF0`；应答统一经 `0x14000B740` **加 `0xE1` 头 + len+1** 再发；读缓冲 `0x80000`（`0x140009C70`）；上游帧解析无解密、未知头即 `[Connection] Protocol header error` 关链；Type 1/2 溢出按"此前是否有积压"判（`0x140015240`） | ✅ 同 | 🟡 `UpstreamConnection.cs` **130 行**：单 `ClientSession.SendAsync` + 5s 超时（`ClientSession.cs:9,27`），无有界队列/无 Type 1/2 分类；`ChatProtocol.cs:153-179` E1 包裹 ✓；`:412-419` 未知 head 打日志但不关链（原生 `0x14000BF20` 无 default 体同样不关，只是零日志） | ✅ `UpstreamConnection.cs:18` `0x80000` 有界、`:186-198` Type 1/2 判据（NATIVE-QUIRK 12）、`:363` 单写泵 channel、`:424-430` `SendAsync(offset)` 半写续传、`:235` 上游解码 `0x80000`、`SocketException` 不重放旧 0xE1 |
| 29 | 限流 `MaxPacketPerSecond` | ✅ `0x140014870`：`now-last > 0x3E8` 重置 → `++count` → **`count >= Max` 即拒并关链**（第 N 帧就拒）；`[PacketPerSecond] Max Packet Rechazed PacketCount[%d/%d][AuthIndex:%d][Name:%s]` | ✅ 同 | 🟡 `ChatServerHost.cs:597-610`：窗口 `>= 1s` 重置（原生 **严格 `>`**）、判据 **`> Max`**（原生 `>=`）→ 每窗多放行 1 帧；无原生限流日志 | ✅ `ChatServerHost.cs:1230-1254`：`> 1000ms` 重置、`++` 后 `>= Max`、日志逐字（`Rechazed` 拼写原样） |
| 30 | 多语言 / 编码 | ✅ 纯 ANSI 字节直通：无 `MultiByteToWideChar`/`WideCharToMultiByte`（150 导入实测 0 命中），`char*` + `WriteFile` 原字节；名字/消息按字节比较与透传（客户端 ACP 决定含义） | ✅ 同 | ✅ `Encoding.Latin1`（`ChatProtocol.cs:18`、`ServerLog.cs` UTF8 写入主 LOG） → 🟡 主 LOG 用 UTF-8 写（原生原字节） | ✅ 全线 Latin1（`ChatProtocol.cs:18`、`MessageLog.cs:132`、`ServerLog.cs:33`）→ 字节无损往返；🟡 无 codepage 概念（与原生等价，只是不做 GBK→Unicode 语义化） |
| 31 | 脏词过滤 | ➖ 原生无（无任何 word-filter 串/表；`recovered_strings` 与二进制扫描均无过滤表） | ➖ 同 | ➖ 无 | ➖ 无（`S21-ChatServer/src` 无 profanity/badword 标识） |
| 32 | 聊天落库 | ➖ 原生不碰 DB（导入面无任何 DB 客户端；`MESSAGE_LOG` 是唯一落盘） | ➖ 同 | ➖ 无 | ➖ 无（csproj 仅引用 `MuServer.Protocol`） |
| 33 | GUI / 授权 | 🟡 `0x1400087C0` Win32 窗口 + 菜单（0x68 关于/0x69 退出/0x6E IP 对话框 `0x140006B30`）+ `0x140009540` 的 `MessageBoxA("You are running a FREE version…")`；许可在 `.themida/.boot` 内（`EuropeLicenseServer`/`NewLicenseServer` 两键）→ **静态只证存在，行为不可证** | 🟡 同代码；`.boot` 大小差 123,904 B（S21 3,574,272 vs S20 3,698,176）、`.themida` 5,717,300 B 不同 → 许可/启动行为**未证** | ❌ 控制台程序，无 GUI/无授权（`OutputType=Exe`），许可键不读 | ❌ 同（控制台程序），许可 2 键不读；🟡 属登记差异（总账 §5.3「GUI/授权弹窗未复刻」），非新缺口 |

**矩阵规模**：33 行 × 4 列 = 132 格，132 格全部带锚点。分布：

| 列 | ✅ | 🟡 | ❌ | ➖ |
|---|---:|---:|---:|---:|
| S20原版 | 29 | 1 | 0 | 3 |
| S21原版 | 29 | 1 | 0 | 3 |
| S20重写（15 文件 / 3,241 行） | **7** | **18** | **6** | 2 |
| S21重写（20 文件 / 9,225 行） | **25** | 5 | 1 | 2 |

读法：差距全部集中在 S20 重写列（🟡18 + ❌6 = 24/33 行不达标）；S21 重写列 5 处 🟡（#11 加严日志、#23 `ControlIPActive=0`、#25 缺 2 许可键、#27 dump 文件名、#30 无 codepage 语义化）+ 1 处 ❌（#33 GUI/授权）——**现已全部收口或登记为接受差异**（见 §四）。

## §四 差距清单处置终值（原 A §3 压缩）

### 4.1 S21 重写侧（8 条，全部已闭/已登记）

| ID | 差距一句话 | 处置终值 |
|---|---|---|
| P1-05 | `ControlIPActive=0` 语义：原生≠1 全放 vs 重写拒全，方向登记 | **已闭合**：`ChatServerHost.cs` deny-all 门 + 启动告警；`ControlIpDisabledAllowsAll=1` 复刻原生。★ 11-05 终版：原生 ≠1 = **全放**（非 deny-all），重写拒全系有意加固（手册 §四/§五） |
| P2-06 | pending 限长位置：原生"存不限/投递限"，重写"存即限" | **已登记**（可观察结果等价，票据载荷不同）；总账 §5.3 |
| P2-10 | 主 LOG 行集含自造运维行 | **已登记**：格式对齐、行集不对齐口径（总账 §2.1 日志行） |
| P3-01 | 崩溃转储文件名/路径与原生不同 | **已登记**接受差异（手册 §五 崩溃行） |
| P3-02 | 不读 2 个原生许可键 | **已闭合**：`ChatServerOptions.cs:137-138` 读入两键 → `status.json.licenseKeys`（`VerifyConfigurationSurfaceParity`） |
| P3-09 | PACKET_LOG 是重写自有面 | **已登记**：仅 `EnablePacketLog=1` 创建；手册/总账标"非原生" |
| P3-10 | BANNED_IP 原生双闸死路 | **已登记**：双闸机理（注册 `<2` 闸 + 写点 `a2<count` 闸）入手册 §五；重写不建=忠实 |
| P3-11 | status.json 扩展键为重写自有 | **已登记**，不动 |

### 4.2 S20 重写侧（13 条，维持原判不排期——S20 只作对照参考）

P0-01（无 DESX 层，C3/C4 断线）、P1-01（未知 head 断线+撤 IP）、P1-02（无 30s 空闲回收）、P1-03（出货默认 CaptureOnly=1/上游关）、P1-04（C2 形态认证被拒）、P2-01（空房 30s 判据）、P2-02（A2 回落条件不等价）、P2-03（主名快照无条件覆盖）、P2-04（A0 首帧失败回滚销房）、P2-05（A1 失败文案族缺+撤销票据）、P2-07（日志格式+无 MESSAGE_LOG）、P2-08（无 2048 派发闸）、P2-09（双监听）、P3-03..P3-08（限流 `>`/钳位/幽灵键/status 14 键/无崩溃转储/无有界队列）。修复路径即"移植 S21 现实现"，S21 侧对应落点已在 §三 矩阵逐行给出。

## §五 N-01..N-21 缺口台账（原 B §3 压缩为一行式终值）

> 原判级别为 10-29 复核时的分级；全部已于 2026-11-04 复验收口。复验证据 = 现树 `N-xx` 注释 + 台架用例（`GapRegressionSelfTest`/`IntegrationSelfTest`）+ 伪码逐字复验（N-01/N-02/N-03 对 `0x140006370`/`0x1400133A0`）。

| ID | 级 | 缺口一句话 | 落点 / 复验锚点 |
|---|---|---|---|
| N-01 | P2 | `room out of range` 分支不消费票 ⇒ 票可重放（原生 AuthGet 先置 state=2 再查范围） | `ChatRoomRegistry.cs` `N-01` 注释；`GapRegressionSelfTest.VerifyTicketOutOfRangeIsConsumed` |
| N-02 | P2 | A1 房不存在时 `[RoomUserCount]` 打 -2，原生 -1 | `IntegrationSelfTest.cs` `N-02` 注释（`0x1400133A0` 逐字复验） |
| N-03 | P3 | A1 房号 ≥5000 多打 `Max Invitation req`（原生越界 return 0，不打） | `ChatServerHost.cs`/`IntegrationSelfTest.cs` `N-03`；`VerifyInvitationBranchLogValues` |
| N-04 | P2 | Legacy 主 LOG 非 Latin1 字符被吃成 `?`（唯一非 ASCII 日志串） | `ChatServerHost.cs:418` 改 ASCII；`VerifyLegacyMainLogStaysAscii` + 运行期 guard |
| N-05 | P3 | `NATIVE-QUIRK` 计数文档 19/6 ≠ 实测 20/7 | 文档口径落账（20 处/7 文件） |
| N-06 | P3 | 行数三口径未声明（全行/非空行） | 文档口径落账；活值以总账现跑为准 |
| N-07 | P2 | A1 空名少打原生 `[AuthManager][AddUser] Name -> Invalid Format` 行 | `ChatRoomRegistry.cs` `N-07`；`VerifyInvitationBranchLogValues` |
| N-08 | P3 | `ReinviteSlot` 存"缺失槽号"，原生 `+20` 存"发送者成员号"，两处日志错值 | `ChatRoomRegistry.cs` `N-08`（PendingSenderIndex 分立） |
| N-09 | P3 | 解码器 2×buf 溢出静默关链零日志 | `ChatServerHost.cs` `N-09`；`VerifyDecoderOverflowIsRecorded`；H-11 积压等待（`VerifyReceiveBacklogWaitsLikeNativeAsync`） |
| N-10 | P3 | `status.json` 第二套 `exited` schema 未登记 | `Program.cs` fatal 变体 + 镜像 `status.fatal.json`，总账 §五 状态行 |
| N-11 | P3 | `WrapDataServerResponses=0` 上游帧比原生少 1B | 启动 WARN（`ChatServerHost.cs` `N-11`）+ 手册 §五 回程调试行 |
| N-12 | P3 | 随包 ini 16 键 vs 模板 17 键缺 `ControlIpFallbackAllow` | ini 双件对齐（`VerifyConfigurationSurfaceParity`/`ReadIniKeys`） |
| N-13 | P3 | 生产零调用成员 10 项无标注 | `TEST/PROBE ONLY (report C8 N-13)` 注释落码（`ChatRoomRegistry.cs` 等） |
| N-14 | P3 | `WriteStatus` 持锁做磁盘 IO 串行化客户端路径 | 三段内容版本缓存 + 不变跳盘（`VerifyStatusRoomSnapshotThrottle`/`VerifyStatusWriteDedupe`，低-8 同源闭合） |
| N-15 | P3 | `ip-control.request` 一条坏行毒批整批回滚 | 逐行隔离（`ChatServerHost.cs` `N-15`；`VerifyIpControlLineIsolation`） |
| N-16 | P3 | `#` 行首注释容忍为非原生口径 | 手册 §五 INI 行登记（无可观察差） |
| N-17 | P3 | 上游 `0x50` 只认 ShortPlain | `ChatProtocol.cs` 收 `ShortPlain or LongPlain`；`VerifyLongHeaderIpAuthorization` |
| N-18 | P3 | DESX `pad>7` / 重建长 <头长 两条加严未登记 | 手册 §二 收方向行登记 |
| N-19 | P3 | A0 行序与原生不同（create 行须在 AuthAdd 告警前） | `ChatRoomRegistry.cs` `N-19` collector 保序；`VerifyCreateRoomLogOrder` |
| N-20 | P3 | A2 重邀失败多打一行自造 WARN | 删除自造行（原生 AuthAdd<0 静默） |
| N-21 | P3 | `--port` 覆盖不做范围校验（ArgumentOutOfRangeException fatal） | `Program.cs` 严格校验 0..65535；`VerifyPortArgumentStrictness` |

## §六 覆盖证明（原 B §3.1/§5 压缩保留）

原 B 复核轮扫过的模式与结论（快照值，现值以总账/现跑为准）：

- **客户端 head 闭合性**：0x00 认证 / 0x01·02 静默 / 0x03+default `[PacketNormalUnk]` 双行保连 / 0x04 广播+A2 / 0x05 保活——与伪码 `0x14000B300` 逐分支一致。
- **上游 head 闭合性**：0x50 授权（失败→`malformed … ignored`）/ 0xA0 双应答 / 0xA1 邀请 / 0x00 注册确认 / default WARN——全闭合。
- **ini 键**：17/17 全被读且生效；"读了但没用"=0（`WrapDataServerResponses` 风险由 N-11 收口）。
- **status.json**：20/20 键真写；`exited` 变体 N-10 收口。
- **ip-control 4 指令 + stop.request**：全部可达。
- **锁覆盖**：`_statusSync → _sync` 单方向无反序；registry 回调锁外 flush；N-14 收口后写盘移出热路径。
- **Dispose/句柄/未观察 Task**：无泄漏点、无未观察异常逃逸。
- **伪码主链核对范围**（原 B §5）：分派 `0x14000B300`、认证/票据 `0x14000AC20/6370/6010/6200`、房间表 `0x140013460/12BD0/12E30/13610/131B0/12F00/12FF0`、A0 `0x14000B980/13100/12DF0`、A1 `0x14000BCB0/133A0`、聊天/重邀 `0x14000A660/173C0`、分帧限流 `0x140014870`、DESX `0x14000F5E0/F180/F6F0`、发包 `0x14000B740` —— 逐环节结论见原册（git 历史）；差异全部落入 §五 N 台账并已收口。

## §七 反证章与未证项（原 A §4 压缩）

| # | 假设 | 结果 |
|---|---|---|
| F-01 | "S20 有而 S21 没有的 head" | 证伪失败：三路证据（.text 逐字节/42 函数 SHA/38 串计数）全等 |
| F-02 | "S21U 的 18 B 差异是源码改动" | 证伪失败：第三份 S21A 对 S20U 0 B 差 ⇒ 解包伪影 |
| F-03 | "重写漏了 ini 业务键" | 8 业务键全在；只有 2 个许可键确实漏（P3-02，已闭合） |
| F-04 | "`MaxIpConnection` 是原生键" | 证伪失败：五件二进制 0 命中，重写附加 |
| F-05 | "`PACKET_LOG` 属原生日志族" | 证伪失败：原生只有 LOG/MESSAGE_LOG（P3-09 口径） |
| F-06 | "Ghidra 字符串导出缺串" | 方法论坑：`[regex]::Escape` 与 `-SimpleMatch` 不能混用；改法后全命中 |
| F-07 | "`[PacketNormalUnk]` 落 MESSAGE_LOG" | 证伪失败：`C370` 槽位实参恒 0，落主 LOG 才对 |
| F-08 | "重写 `[10/10]` 应为 `[11/10]`" | 原生第 11 人静默覆写槽 0、第 12 人才 `[11/10]`；重写早一次准入=登记差异 |
| F-09 | "`ControlIPActive` 只是开关" | ★ 原判"0→deny-all"系 WSAAccept 极性误读，11-05 终版：≠1 = 全放（见横幅 4） |
| F-10 | "45 条用例虚报" | 定义数核实成立（33+12+8） |

未证项（U-01..U-06，10-29 时点）：票据 `[30,40)s` 窗口活体、C4 真包、`.themida/.boot` 壳层、构建/台架复跑、GBK 真机样本、30s 回收 socket 归属。**后续闭环情况**：U-04 已闭（10-30 C10 轮与本轮 11-06 复跑全绿）；U-05 协议面已闭（11-05 L-19）；U-01/U-02/U-03/U-06 仍开或不再追（总账 §5.1）。

## §八 与总账冲突 10 条的处置（原 A §5 压缩）

C-01（行数陈账）→ 总账改"以现跑为准"；C-02（BANNED_IP 双闸机理）→ 手册补全；C-03（PACKET_LOG 非原生）→ 口径修正；C-04（ControlIPActive=0 语义）→ P1-05 收口 + 11-05 终版再订正；C-05（重名 Ordinal 是"忠实"非"加严"，S20 的 IgnoreCase 才是偏离）→ 已按实测改判；C-06（发方向 wrapper 订正旧档跨域误比）→ 手册 §二 为准；C-07/C-08/C-10 无冲突；C-09（A2 失败帧 42..44 字节）→ 后由 10-28 活体 + 设计偏离锁（P3 ⑤）闭合。

## §九 附录

复跑命令（原 A 附录 A）：`tools/diff_text.py`（.text+42 SHA）、`tools/scan_strings.py`（38 串计数）、`tools/locate_literal.py`（字面量定位），输出 `tools/*.out.json`。两季重写规模（10-29 时点）：S21 = 20 文件 / 9,225 全行；S20 = 15 文件 / 3,241 行（无 `ChatDesx.cs`/`CrashDump.cs`/`MessageLog.cs`，清单见原册附录 B）。

## §十 退役内容索引

原 B 册以下章节随合并退役（git 历史可查）：§1 数字漂移定案（8,655/9,225/8,363 考古——活值以总账现跑为准）、§2 §五 逐条现况复核（活值已被总账 §五 吸收；仍开项 C7-07 确定性交错用例、C7-11 回填改名失败需人工均已登记总账 §5.1 现场/并发行）、§4 证据不足清单（7 条：58 自造行无基线、L-06 动机、N-17 上游解码、用例"活"强度、42..44 活体、L-13/19/20/22/14、XSV 跨域——分别由后续轮闭合或登记于总账 §5.1）、§6 复跑清单。
