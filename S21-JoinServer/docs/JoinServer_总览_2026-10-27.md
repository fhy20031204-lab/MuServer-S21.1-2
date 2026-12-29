# S21 JoinServer 统一总账（功能现状 × 开放缺口）

> **本册是 JS 唯一的现状入口**：§一 当前结论、§二 功能面现状、§三 开放缺口、§四 验证与复跑、§五 文档与证据。
> 逐轮修复叙事只住 git 历史，本册只留现值；协议与原生依据见 [技术手册](JoinServer_协议与取证手册.md)，逐条对拍与证据锚见 [缺口台账](缺口台账/)。文件名日期 = 立档日，非最后更新日。实装结论以 `CaptureOnly=0` 为前提。
> ★ 2026-11-05 精简改版：已闭缺口并入 §二 简写（证据链只留台账行号/手册锚），§三 只留仍开项。

## 一、当前结论

12 类协议入口（注册/登录/下线/换服/重连/等级/换服清理/写等级/人数上报/账号查询/restore/服务信息）全部有实现，与原生逐入口结构对拍一致（分发器 12 case + default，一手锚 `0x14000a890`，2026-11-05 IDA 复核）。五域缺口台账 45 条缺陷机读现值 **0 open**（verified_fixed 27 · documented_difference 18，`reconcile_gap_ledger.py --check` 可复跑）；2026-11-05 真机 8 例矩阵钉死的最后一处判据分歧 **D-42 已于 2026-11-06 闭合改码**（0x01 成功当场建会话记录，连带 0x02 accept / 0x30 推送两支同族差；GS 侧 25 支身份补设 2026-11-05 先行落码，见 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md) §13.8）。2026-11-05「与原版对帧」台架开张：**12 个头 0x00/0x01/0x02/0x03（含 55 限流支）/0x04/0x05/0x10/0x11/0x20/0x30/0x40/0x50 已全部原生×重写同库逐帧对拍**（0x30 为同日收尾轮首采），对拍中发现的三处真缺陷（换服限流两键单位接反、定长窗 off-by-one、0x04 记录在案支的账号窗源）当场修掉；对拍金样钉进 `SelfTest.VerifyNativeGoldenVectors`。**真 GS＋真实客户端的完整链路（L6）仍无通过证据**；机读账通过不代表零缺陷。

## 二、功能面现状

下列文件均位于 `src/`。已修好的能力只留一行现值；证据链按台账行号（[缺口台账](缺口台账/) JS-A..E）与技术手册锚查。

| 功能 | 当前行为与要点（含已闭缺口简写） | 主要源码 |
|---|---|---|
| 注册/服务清单 | 注册 ack 先行；已有清单**只向新注册者**回放 `C1 5D 50`（零 blob 不合成）；人数广播 `C1 0C 40` 含上报者、距上次 ≥6000ms；服务信息**以 16B IP 为键 insert-only**（重复上报不覆盖；同槽换 IP 原生会多 map 节点而槽模型单值＝已登记差异）。回放侧已按原版真机金样逐字节钉死（新注册者一次回放 3 条 93B：`[3..0x13)`＝点分 IP ASCII 补 NUL、`[0x13..0x5D)`＝74B 透传块），`BuildServerInfoBroadcast` 与三条原版帧逐字节相同并进 SelfTest golden vectors；**上行侧（GS 怎么构造这 74B）未采 → §三** | `JoinServerHost.cs`、`JoinProtocol.cs`、`ServerRegistry.cs` |
| 登录/口令/顶号 | 口令基准按 `MD5Encryption` 分叉（真机定死并改码，台账 D-14/D-01/D-15/D-16）：**明文支**＝会话记录 `+0x48` 副本、无记录才现查 `memb__pwd`；**摘要支**＝恒现查列（分支自带 `SELECT memb__pwd`，查不到行⇒`[46]=2`）。`[118]`/`[0x76]` 非零＝跳过重复支、照常验证并回帧（一手 `0x14000b6f1`；`HonorLoginBlockedFlag` 默认 1＝原生语义）。**`[46]=97`＝HWID 形状门早退拒登**（真机三档对照改判＋已改码，D-JS-9 已闭；规范形状才查 `BanMacInfo`）。重复登录支仅在「记录存在且 `[0x76]`==0」时执行（口令命中→3＋向旧 GS 推 `C1 20 30`，先回帧后踢）。**`[46]=1` 成功支当场建会话记录**（D-42，2026-11-06 落码：`TryAddLogin` insert-if-absent，+0xB2/+0xB8/+0x48 有真机钉证、+0x40/+0x68/+0xB4 取应答同值登记为微选择；insert-if-absent 不做 upsert 以免踏平在途换服）⇒ 第二 GS 对同账号 0x01 回 3＋顶号、本连接随后 0x40 回 25、0x02/0x30 走记录支（均与原生矩阵一致）。回帧 `[6..16]`＝请求账号的小写化回显（真机一手，`NormalizeAccount` 现值正确）。`[46]` 四档（0/1/2/3）真机采齐，1/3 支回帧带 AccountIndex/凭据/bloc_code/guid/等级/到期文本（与 0x40 同组字段），应答 1 立即写 MEMB_STAT——两个旧兼容开关（`LoginResponseLegacyFill`/`LoginWritesConnectMemb`）已删。本季 `memb__pwd varchar(10)` 装不下 32 字符摘要⇒摘要模式在本交付包内对 10 字符形态一律回 0，无「命中」格可测（库形限制，非协议缺口） | `JoinServerHost.cs`、`WzMd5.cs`、`AccountRegistry.cs` |
| restore/换服/下线 | 账号原子预占＋**HWID 名额原子预占**（同 HWID 并发 restore 恰好一个胜者；FreeServer/例外/短 HWID 不预占）；restore 全门序（**0x40 的 25 门＝「MEMB_STAT 行存在」**，两侧逐例一致；HWID 限量、`bloc_code`→25 等）；换服严格 Cur<Max＋三表限流＋**先回帧后写库**（`[43]` 结果、`[68..71]` 剩余秒；55 门＝`req[0x34]==1`、档位 `req[0x35]`，`PenaltyTime` 秒×1000、`MaxSwitchServerTimeCheck` 毫秒裸比——`FromNativeKeys` 曾把两键接反，已修，台账 C-38/D-35/E-35 改判一致）；重连按 16B 戳全等门（**戳错也回帧** `[42]=4`，原版不断链）；下线 `+0x30`==1 短路＋30 秒换服窗；断链清理 DB 失败延后重试；**WZ_CONNECT/DISCONNECT 第 3 参（IP）原样透传，绝不以 GS 地址顶替**（D-07 收口）；0x01 写的行在 0x02 与连接关闭两处回落（D-43 已闭，「假在线」已修）；未注册发送者四处身份兜底统一 `0xFFFF`；-5＝管理 GUI 踢人语义（无对等物，status.json 代原生窗口）；**回帧账号窗是原样 memcpy**：0x02/0x03 完全原样（大小写＋NUL 后尾巴都保真）、0x40 就地小写留尾、0x01 连尾巴一起清零、**0x04 分两态**——无记录拒绝支＝就地小写留尾、记录在案的每一支＝记录账号（`C:8721-8722` 从记录回抄，2026-11-05 收尾轮成功支真机定死并改码，`RecordAccountWindow`）；**归一化方向＝小写，就地小写只发生在 0x01/0x04/0x40、记录查找键三头（0x02/0x03/0x30）都走归一化**（台账 C-18/C-23/D-19/C-39；复跑 `tools/js_native_window_echo_probe.py`、`tools/js_native_move_window_probe.py`、`tools/js_native_account_query_probe.py`） | `AccountRegistry.cs`、`AllowConnectionManager.cs`、`JoinServerHost.cs` |
| 等级/数据库 | 9 个仓库接口全参数化；已知数据库故障吸收（`SafeAccountRepository`）；等级写入 UInt16 转 int；0x05 无状态记录静默不回、无行回 0、有效期 [34..53]；连接凭据双空⇒Windows 集成认证（原版发行包形态）＋`MUJS_DB_*` 环境变量覆盖，端点缺省 `localhost,1433`（G11/G13，真库例已验） | `AccountRepository.cs`、`SqlAccountRepository.cs`、`SafeAccountRepository.cs`、`JoinServerOptions.cs` |
| 接入/名单/发送 | 双 TCP 监听**共享容量临界区**（双端口争 1 容量只接纳 1）；IP 空表拒全；三张名单解析按原版 CMemScript 口径收口（A 域 12 行 2026-11-05 按现树改判一致）：`end` 逐字节同文（四窗口 `65 6e 64 00`，无第二候选）、仅 `//` 注释、atof 数值、`*` 哨兵＝`dword_14002602C` 的 **`-1.0f`** ⇒ 名额 -1＝门恒关（与缺名单同向 fail-closed；`SentinelValue` 已由 `int.MaxValue` 改 `-1.0` 并取消负值过滤）、段 0 取末值/段 1 键 16 位回绕/落单值按残留 0 插行；**名单热重载＝主侧自造运维分支**（2026-11-05 收尾轮活体：改盘上名单后 18 秒原版 `DAT_1483257C0` 恒 10 ⇒ 原版无周期重载，台账 A-09；`ListReloadWatcher` 按 D-40 口径登记，部署可关 `ListHotReload=0`）；定长窗一律 `capacity-1`（D-44 off-by-one 已修，末字节恒 NUL）；有界发送队列和超时/失败清理 | `JoinServerHost.cs`、`AccessListScript.cs`、`AllowConnectionManager.cs`、`ListReloadWatcher.cs` |
| 运维/取证 | UDP 心跳 8B `C1 08 02`（`[3]`=GUI 栈残值非协议字段、载荷＝收包环待派发计数、`len+8>0x80000` 上限门、目的地取 `ConnectServer*` INI 键）；清扫与 UDP 均 1 秒（WM_TIMER 100/101 与 S13 `TIMER_1000/2000` 对应）；换服超时清扫只动 move 置位且 ≥30000ms 的记录；四通道日志、MiniDump、status、捕获/回放工具 | `ServerLog.cs`、`CrashDump.cs`、`JoinCapture.cs`、`Program.cs`、`JoinServerOptions.cs` |

冷启原生槽初值即 0xFFFF，但不能扩大为所有原生状态逐字节等价；机读账 {verified_fixed 27, documented_difference 18, open_evidence 0} 由 `reconcile_gap_ledger.py --check` 现跑，注记只经该脚本写入。

## 三、开放缺口

| 范围 | 尚缺什么 | 验收条件/依据 |
|---|---|---|
| L6 完整链路 | 真 GS＋真实客户端登录→restore→换服→重连→顶号→下线整链（旧三项障碍——客户端年龄警告页不进、EXDS 未监听 55981、实机 CS `JoinServerPort` 指向 ChatServer——均属部署/客户端环境）。逐头真机对帧已收口：12 个头含 0x30 全部原生×重写同库对拍，0x03/0x04 成功支账号窗已用「大写＋NUL 后尾巴」形态验过（2026-11-05 收尾轮，`tools/js_native_move_window_probe.py`，0x04 记录在案支改码对齐）；D-42 落码（2026-11-06，见 §二 登录行）后进世界腿改收 25（GS 按 accept＋补身份处理），L6 还须在真机序列上把「登录→0x40 得 25→进世界」这一新形态跑通 | 真实客户端与服务端日志/帧对照；假仓库集成和真库脚本不能替代。⚠ 探针会在原版服表占一个槽并向在册 GS 广播下线帧 ⇒ 用专属实例、服码取 255 这类发行范围外的值；台架 ini 必须与发行包逐键对齐（关键＝`NewLicenseServer = 1`，方法五条见[技术手册](JoinServer_协议与取证手册.md)）。GS 侧配套收尾（撤进世界 0x40 发送＋25 支切回原生断链）与 per-HWID 名单语义变化归 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md) §13.8，不由 JS 台账承载 |
| 名单/设施静态证据残余 | E-4（三张名单 loader 的调用点/路径在 dump 内 0 行，reader 在 Themida VM 段；**「是否热重载」维度已闭**：2026-11-05 收尾轮活体证明原版无周期重载，主侧热重载改记主侧自造分支，见 §二）、E-5（日志槽注册者与阈值写者）、E-6（错误文案去向）、E-7（崩溃转储触发者）；ini **字符串键逐键缺省**（JoinServerODBC/USER/PASS/CustomerHardwareId——只影响连接串拼装/license 横幅；**数值键非法值降级已闭**：2026-11-05 收尾轮 runB 活体采样钉死 atoi 口径，主侧 `NativeAtoi` 已对齐并钉 SelfTest） | 需运行期取证（VM 内，x64dbg 车道）；E-2（`end` 关键字）与 E-3（`*` 哨兵 -1.0f）已于 2026-11-05 IDA 一手闭账。声明不复刻项不改判：A-05/A-06（fail-fast）、A-08（1s 解析看门狗）、A-17（BOM 丢首条）、A-20（大小写比较器与 32B 截断）。取证件 `.ida-mcp/_js/_js_cmemscript_keyword.json`、`.ida-mcp/_js_ini_probe1/_js_live_sample_44184.json`；⚠ 关键字类常量必须走 IDB/xref（重叠段使 PE 直读失真） |
| 0x50 上行侧 | **「GS 侧构造」已证否（2026-11-05 收尾轮，[联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md) §2.5）**：GS 镜像字节层＋IDA 指令立即数层双扫 `C1 5D 50` 构造点 0 命中（阳性对照命中），与 GS 车道 10-25「没有 0x50 发送者」互证 ⇒ 0x50 handler 的上行面只服务异构/CS 客户端。残余：交付 JS 回放 3 条的**逐条发送者归属**未标定（first-seen insert-only 跨会话累积，静态面只能解释重写 CS 一条），归 CS/Chat 车道受控活采 | 回放侧已按真机金样闭账（SelfTest native golden vectors） |
| 旧季/逐函数证据 | S12 服务端矩阵已复核（`Sprotocol.cpp` 15 个启用 case 与手册一致，无新增缺口）；S13 自身缺陷不作判据；历史 368 函数/195 功能口径不代表当前全量验收 | 以服务端实际职责复核；机读账现跑 |

跨服现值查 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md)，相邻服务的名单、地址/票据边界不能由 JS 自检代结。

## 四、验证与复跑

仓库根目录执行（PowerShell）：

```powershell
dotnet build S21-JoinServer/src/MuServer.JoinServer.csproj -c Release
dotnet S21-JoinServer/src/bin/Release/net8.0/JoinServer.Rewrite.dll --self-test
dotnet S21-JoinServer/src/bin/Release/net8.0/JoinServer.Rewrite.dll --integration-test
python S21-JoinServer/tools/reconcile_gap_ledger.py --check
dotnet run --project S21-JoinServer/docs/evidence/join-audit-20261029/Probe.csproj -c Release
```

最后一项为防回归探针：双端口竞争峰值不得超过容量，同 HWID 竞争须恰好一个胜者；退出 0 表示受测交错保持约束。⚠ 探针容量阶段固定 35 秒期限，慢环境可能未跑完 60 轮就取消宿主继而报连接拒绝——期限导致的退出不是容量断言失败（[证据说明](evidence/join-audit-20261029/README.md)区分复现与回归语义）。

2026-11-06 现值：`--self-test` 513 断言（含 native golden vectors：0x0C 40 三帧、`C1 28 02` 短路帧、0x30 `C1 28 42` 命中帧、0x04 成功帧、原版 ini 非法值降级五形态、D-42 `TryAddLogin` 插入/拒重复钉）、`--integration-test` 413 断言（含 D-42 相：登录建记录字段钉、裸 0x01→0x40 回 25、0x30 推登录-only、第二 GS 0x01 回 3＋顶号帧、0x02 accept 腿）、`reconcile_gap_ledger.py --check` 全绿。

构建输出不会自动更新 `binx` 或 `E:/MU单机/S21/RewrittenServers`；源码通过不等于部署副本已更新。真库脚本会操作配置指定的数据库，使用范围和脚本入口只在手册维护。

## 五、文档与证据

| 入口 | 用途 |
|---|---|
| 本文 | 当前功能、开放缺口和复跑（唯一现状册） |
| [技术手册](JoinServer_协议与取证手册.md) | 线路布局、状态契约、数据库语义、多赛季参照与接受差异 |
| [缺口台账](缺口台账/) | `JS-A..E` 五域逐条对拍（宿主/套接字/分派/账号链/接入控制，195 行）＋机读 JSON＋函数索引（2026-11-05 起旧 `_defects_all.txt`/`_fix_contract_20261024.md` 退役：逐条现值以五域分册承载，施工契约在 git 历史） |
| [多季对照](多季对照/) | S13/S9.5·S12/S16/S20.2×S21 多赛季功能与结构对照主册（2026-11-03）＋四分册机读对＋老季功能面证据档（2026-11-04 自 `_功能面对照/join` 迁入） |
| [函数对照](函数对照/) | 当前源码 329 函数 × 7 模块逐函数注释与对照（2026-11-05 自 `_函数对照表/S21-JoinServer` 迁入；**库外件口径随迁**：冻结基数，不得当完成度依据）；子夹 S20 取证材料（未随仓分发）（S20 取证材料（未随仓分发））（2026-11-06 自 `_函数对照表/S20-JoinServer` 迁置）＝已冻结的 S20 重写快照 171 函数注释底稿，仅跨季参照 |
| [复现/回归材料](evidence/join-audit-20261029/README.md) | 探针、原始日志、哈希和历史核清档 |
| git 历史 | 修复归档与功能×函数对照检查册（2026-10-31 重写轮退役）；逐轮修复、裁决记录与逐入口对拍快照 |
