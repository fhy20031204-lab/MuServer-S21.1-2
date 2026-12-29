# S21 ConnectServer 统一总账（功能现状 × 开放缺口）

> **本册是 CS 唯一的现状入口**：§一 功能面现状、§二 开放缺口、§三 接受差异与决策边界、§四 验证与复跑、§五 文档与证据。
> 按日期/轮次的修复叙事只住 git 历史，本册不承载。协议/原生依据见 [协议面取证](ConnectServer_协议面取证_2026-09-28.md)，客户端配置见 [main.devs 参数](main.devs_连接参数定位_2026-10-23.md)。

## 〇、读法与口径

- 判据 = **实装 ≠ 可达**：必须落到生产分派/收发链；三季对照（S12/S13/S17~S21）以 **S21 原版二进制伪码/活体**为最高权威——对旧季的差异若属「S21 原生即如此」，判代际演进而非我方缺口（head/sub 码值、常量、跨代帧长一律不算差异）。
- 一切数字（规模/断言数）现跑（§四命令）；不另造完成率（历史分母混有 GUI/扩展/旧季功能，已撤销）。
- **2026-11-04 全量复核**：修复轮悬置项（28 号 17 条 + 32 号净新增 6 + 34 号 JS 六条 + N4-A-01..13 + 台账 #88 词法器）逐条对码核实**全部闭合**；**A-5 亦已同日落码**（代码面闭合，剩真客户端对拍，见 §二）；开放缺口以本册 §二 为准，闭合账见 [前轮审计归档](缺口台账/前轮审计归档_28至34号_2026-11-04.md) §一。
- **2026-11-05 复核轮**：§一/§二 逐项对码抽查（E-13 键面、2048 双门、F4 06 升序、A-5 末字节落码与注释订正）无漂移；四级验证链（构建 0 警 0 错 / SELF-TEST / INTEGRATION / CS35）复跑全绿。两处现值订正：**A-5 已随 `864e685d`（2026-11-04）入库**——§二「工作树未提交」旧述作废；真客户端收尾增记一条部署接线拦路项（选服广告地址须本机可达，见 §二 发布行）。构建注意：常驻测试实例自 `src/bin` 运行会锁 `MuServer.Protocol.dll`，默认输出构建报 MSB3021；复跑时给构建加 `-p:BaseOutputPath=bin/verify1105/` 一类隔离目录即可（本轮即按此，§四）。
- **2026-11-05 施工轮（部署+对拍）**：① **repair37 候选生成→Check→Deploy**——A-5 构建上部署位（67 文件哈希核对，备份 `build/cs-repair37/deployment-backup-20261105-042159/`），部署位 JS ini `JoinServerPort` 55971→55970 对齐（联动台账 row88 口径）；栈自部署位重启（44405=A-5 构建，JS TCP connected + GS(20) online）。② **选服广告接线拦路项已闭**：`192.168.200.100/24` 绑 Loopback（SkipAsSource=true），本机全栈端口实测可达，main.devs 无需动（联动台账 2026-11-04 行①记 **已闭**）。③ **伴随帧 wire 对照闭环**（§二该行）。④ **A-5 wire 侧验证完成**：部署位 ServerList 条目 20 PasiveServer=1（热重载生效），重写 F4 06 条目末字节=1、原生同机制 echo=0，与 11-04 换位探针互证。⑤ 长跑探针起跑（§二 timer 行）。**新增拦路项**：厂商客户端 Main.exe 启动崩溃带（连 CS 之前 APPCRASH，见联动台账 2026-11-05 行），真客户端显示/登录两项滞留人工。
- **2026-11-06 复核轮（三路对码，不新立文档）**：① 台账/多季对照/本总账三路交叉审计 + §一/§二 全部代码性声明逐条对码（HEAD=`091c047`，src 工作树干净）——声明与代码**无漂移**；两处账面漂移都在旧台账页（CS-E 的 E-13、CS-D 的 D-20「文件序」，页面过期、代码早已闭合，台账页已加现值横幅销案）。② 验证链复跑全绿：构建 0 警 0 错 + SELF-TEST PASSED + INTEGRATION-TEST PASSED（隔离输出 `bin/verify1106/`，§四命令）。③ B-23/715 独立伪码复核：全库唯一生产点 = accept 线程首读 WSARecv 立即失败支（`0x140010dd0` → `sub_140010900(…,"CSocketManager::ServerAcceptThread",715)`），重写把首读失败同归 555 支、闭环行为相同 ⇒ C1 D4「P3 归因差」定案成立（收进 §二 尾差行）。④ N5-C2-02 证伪销案：`RequireJoinServerForList=0` 时 F4 03 同豁已在码（`ClientSession.cs:706`→`JoinServerAllowsClientRequests`、`SelfTest.JoinLink.cs:141` 断言），台账旧「F4 03 仍恒定要 JS 门」作废。⑤ 函数注释底稿迁入 [函数对照/](函数对照/)（S20-ConnectServer 同轮），库外 `_函数对照表/` CS 两夹撤销；多季对照三件旧册的过期结论已加覆盖注记（见 [多季对照/00-总览与方法.md](多季对照/00-总览与方法.md) §七）。
- **2026-11-06 施工轮（B-23 收尾）**：**P3 尾差三件中的 B-23 落码闭合**——`ClientSession.cs` IOException catch 按原生 `0x140010DD0:110-117` 一手伪码分流：首笔 WSARecv 未完成即败 → `(CSocketManager::ServerAcceptThread,715)`，其余仍走 `(CSocketManager::OnRecv,555)`（34 号 §7.2 序 5 配方里的 `ServerWorkerThread,715` 是笔误，以伪码/总账 §〇③ 为准）；SelfTest 台架 `DisconnectAuditLines` 加第 4 类断言——取 greeting 后须 `Socket.Close()` 发纯 RST（`TcpClient.Dispose()` 会先 `Shutdown(Both)` 发 FIN，FIN 抢先把首读完成成 0 字节误落 754，台架注释已注明）。四条验证链全绿：生产默认路径重建 0 警 0 错 + SELF-TEST（88 PASS）+ INTEGRATION-TEST + CS35（隔离输出 `bin/verify1106b23/`）。**顺带钉死一个复跑陷阱**（§四）：tests csproj 的 `CopyServerRuntime` target 固定从 `src/bin/Release/` 拷 `ConnectServer.Rewrite.*` 覆盖隔离输出——`-p:BaseOutputPath` 隔离跑 tests 时生产码改动若未先按默认路径重建 src，自检验证的是**旧生产二进制**（本轮首跑即中招：SelfTest 新断言生效而 ClientSession 新分支未生效，(d) 场景 555 重复暴露；隔离配方自 11-05 起生产无改动故未炸）。B-23 闭合后 §二 P3 尾差剩 D-13（维持登记）、A-19（维持登记，两路收窄：授权身份簇定簇 + 活体三臂零差异，见尾差行）。**同轮收割 11-05 timer 长跑探针**：探针 A 4h 完赛，P2 泄漏轨迹干净（15 周期残留 0 / 原生 WS 回落 / 线程恒 1 / 清理行无累积），§二 timer 行收线为结论行（P1/P2/拨号轨迹三面全结）。
- 与原生同形的定案不立项、不设改判层；S21 原版确无 DB 面与新闻帧（串扫 0 命中），IGCN/MuEmu/S19 的差异化功能只作可选增强，不进缺口分母。

## 一、功能面现状

代码均在 `src/`（14 个生产 .cs）；生产工程与独立测试工程以各自 `.csproj` 为界。真客户端（Main.exe）已实际消费重写列表面：F4 06 列表 + 伴随帧 + 0x01 FF 真实 HWID + 93B `C1 5D 50` 经 wire 捕获送达原生 JS，300s 踢线在真客户端连接上触发（MUPAK 实机栈，测试实例 `build/cs-repair36/mupak-live/`）。

| 功能 | 当前行为与要点 | 源码 |
|---|---|---|
| TCP 接入/分帧 | 欢迎帧 `C1 04 00 01`；C1/C2 头前缀判定先于尺寸门；固定 2048B 收发门（出站超限改答原生 8B 过载帧）；未完整帧 5s 期限、连接总寿命 300s（绝对寿命 + 30s 扫掠）；受理三门序（AntiDDos→MaxIp→slot）+ 非 cancel 异常 200ms 重试 + 孤儿防护 + 槽耗尽回滚；断连审计按干净 FIN / recv 失败 / 尺寸门分型；违规帧停消费 + Dispose 一次性 | `ClientSession.cs`、`ConnectServerHost.cs` |
| 版本/A8 | `05` 匹配回 `C1 04 02 01`，失配回 168B `C1 A8` 公告（四段 XOR `{FC,CF,AB}` 相位重启 + FTPPort 2B 明文孤岛 + 五字段 CP936 正文，支持抓帧正文覆盖）；解析按运行期探针口径：缺尾段补零、垃圾段关闸、>3 段取前三并告警、未配置 = 闸关 + 启动期告警；FTPPort atoi + 低 16 位；E-13：`LauncherWEBZEN_enabledFristConnection=1` 时 6B 版本请求在比较前把已有 IP 改 type2（strict `==1`，缺省关） | `ConnectServerOptions.cs`、`VersionMismatchFrame.cs`、`ClientSession.cs` |
| 列表/选服 | F4 06 按 code 升序（活体探针定案）；条目末字节 = `entry.PasiveServer`（ServerList 第 2 列记录 type@53 原值，A-5 已于 2026-11-04 落码，换位台架绿）；ServerList 词法器按原生 `sub_14000EE90` 复刻（四类 token、闭引号词界、`//` 注释、数字掩码、unknown 错位语义），重复 code 首条胜出、SHOW 区分大小写；非空列表伴随帧、超过 510 条只回 8B 伴随帧；F4 03 取单字节 code 回 22B 地址；code>255 可列不可选并告警 | `ServerListEntry.cs`、`ClientSession.cs` |
| 心跳/门控 | GS/JS 心跳 16B 帧逐字段对齐原生、10s 有效、UDP 只收不回；默认列表/选服要求 JS TCP 已连 + 心跳新鲜 + load≤1024 + 目标 SHOW/在线；可选 `HeartbeatAllowList`（缺省空 = 原生全收形状，名单外数据报进累积器前丢弃并记 PACKET_LOG）；UDP 绑定失败仅心跳面降级 5s 重试；UDP 短帧日志分行归属 | `UdpFrameReader.cs`、`ConnectServerHost.cs`、`ConnectServerOptions.cs` |
| CS→JS | 真实 TCP 拨号 + 有界发送队列 512KiB；每 IP 首次成功 HWID 登记 93B（`C1 5D 50+ip16+hwid74`，尾 3B 原生全链无消费者）；JS 合法入站帧 log-and-drop 与原生空回调同形；`50` 身份方向全链钉死（CS 首报 → JS 存连接对象 → GS 注册回放，GS 案 80 无读者 = 原生同形）；原生监视器语义已取证（8h 大门 + 5s 重入门、仅断线重建线程），await 模型结构性覆盖同类失败，决策不加活性监测 | `ConnectServerHost.JoinLink.cs`、`JoinLinkSendQueue.cs`、`JoinLinkFrameReader.cs` |
| 准入/HWID | 并发、包速率（每槽 1s 窗、无豁免，默认 15 = 原生实机值）、type 封禁、HWID 正则与登记（坏 HWID type4+354 审计后立即断开）；type0 第六次累计连接硬封，非 0 类型短路该梯子；拒绝日志每 IP 10s 窗口聚合；计数增/回滚同一临界区 | `AntiDdosGuard.cs`、`ClientSession.cs` |
| 配置/运维 | INI 六处取值语义按 Windows P/Invoke 实测口径（首键胜出、`;` 注释、无八进制等）；MemScript 六字段、重载失败保留旧表（心跳字典跨重载存活 ≤1 间隔 + 2s mtime 轮询）；状态/停止文件、后台异常监督重启、启动期 IO 全入 try、Dispose 快照枚举；日志双文件跨日同换、CP936 落盘 | `IniDocument.cs`、`ServerLog.cs`、`Program.cs`、`ConnectServerHost.cs` |

## 二、开放缺口

| ID / 范围 | 缺口（现值） | 验收边界 |
|---|---|---|
| **A-5：F4 06 条目末字节 PasiveServer** | **代码面闭合且已部署（2026-11-04 落码随 `864e685d` 入库；2026-11-05 随 repair37 上部署位）**：原版活体两轮换位探针钉死条目 = code u16LE + load + **记录 type@53**（ServerList 第 2 列原值；PasiveServer 1/3/0 ⇒ 末字节 1/3/0，换位 3/1/0 ⇒ 跟随换位；语义 = 服型显示 0 PVP / 1 Non-PVP / 2 Gold-PVP / 3 Gold-Non-PVP）。`ClientSession.cs` 条目第 4 字节 = `(byte)entry.PasiveServer`、过期注释已订正、自检两轮换位断言绿。**wire 侧验证完成（11-05）**：部署位 `ServerList.dat` 条目 20 已置 PasiveServer=1（CS 2s 热重载），重写 F4 06 条目末字节线上=1；原生探针（PasiveServer=0）同请求 echo=0——同机制异配置，与活体换位探针互证 | 剩**真客户端显示确认一次**（列表页该服显示 Non-PVP / Gold-Non-PVP 型）：受厂商客户端启动崩溃带阻断（连 CS 前 APPCRASH，见联动台账 2026-11-05 行），人工执行；对拍完把条目 20 还原为 0 |
| 发布/真客户端收尾 | **repair37 已部署（2026-11-05，67 文件哈希核对，备份/回滚 `build/cs-repair37/deployment-backup-20261105-042159/`）**；部署位 CS=A-5 构建并已重启实机（JS TCP connected、GS(20) online）；**选服广告地址接线已闭**（192.168.200.100 绑 Loopback，main.devs 无需动）；部署位 JS ini JoinServerPort 已对齐 55970（真原生 JS）。B-23 闭合码（2026-11-06）**尚未上部署位**，待 repair38 轮携带（纯审计行差异，不影响在跑行为） | 只剩**选服→GS 登录一次人工点击** + A-5 显示确认（上一行）。**当前拦路项（11-05 新登）**：厂商客户端 Main.exe 启动崩溃带——直启与 `1 - StartGame.exe` 拉起均于连接 CS 前退出/崩溃（WER `APPCRASH 0xC000041D`@main.exe+0x1dcdb9，启动期零网络），10-31 成功现场不可复现；见联动台账 2026-11-05 行，需人工桌面确认启动方式。另注意：GS 55901 有 ~3 次快速连入 RST 波（台账 11-05 Chat 轮行），登录测试须节流 |
| 原生 timer 活体长跑 | **全程收线（11-05 起跑、11-06 收割定案，本行从缺口转为结论）**：P1 半开黑洞**无**（FIN 半闭连接原生 ~1s/条回收，`ServerWorkerThread,754` 断开行逐条对应，400s 窗口内全新 IP 全流量探活全通、结束后残留持有 0）；**P2 4h 泄漏轨迹干净**——15 周期 ×（每 15min 投喂 25 条 FIN 连 + 全流量探活 + 原生 WS/线程/清理行计数）全部 `residual-native-held=0 fresh=True`，原生工作集 34804K→34820K 平稳后**回落至 22448K**，线程数恒 1，每周期清理行 25~26 无累积，bans=0；P3 RST 批间歇注入后仍 fresh。**type0 第 6 次累计连接硬封活体复现**（单 IP 5 连后第 6 连被 RST——半闭压测须多源 127.0.0.x 轮换，每 IP 梯子 5 次）。**拨号失败轨迹（11-05 定案）**：JS 永不可达（JOIN→死口 55999）下原生 CS **≤11min 内无痕自灭 ×3**（≤3.7/≤11.1/≤5.8min；无 WER/dump/LOG 尾注，干净退出；排除授权中继双绑定变量后仍复现），对照实例（假 JS 持链）存活 27min+ 且 P1 全窗正常——**原生的「长期失败轨迹」不存在：以自灭替代无限重拨**；重写 1..30s 有界退避 + 存活语义实为比原生更耐久的超集（原「已登记差异」改判为「重写超越」）。自灭根因未证（JS 不可达看门狗 vs 授权续期依赖 JS 链，均可解释）——挂账不阻塞，已无在跑探针 | 全套样本 `build/cs-a5-live-20261105/longrun/`（`halfopen_log.txt` P1+P2 全程 / `dial_log.txt` 自灭 ×3 / 探针脚本 `longrun_halfopen.py`+`longrun_dial.py`）；'g'/'d'/'f' 周期 10s/≈1s/300s+δ（`.probe_cs/_p2_*`）；假 JS accept-hold（真 JS 拒回环拨入，见联动台账 11-05 行）；授权中继 1234→1235 复用活栈模拟器 |
| 伴随帧语义 | **wire 对照闭环（2026-11-05）**：原生探针 CS（44505）vs 部署重写 CS（44405）同请求五帧全部同形——greeting `C1 04 00 01`、版本门 `C1 04 02 01`、F4 06 列表 `C2 00 0B`、**伴随帧 `C2 00 08 FF 01 00 00 00` 同位同字节**、F4 03 22B 地址帧逐字节相同（`192.168.200.100\0`+55901）。差异仅数据面：列表 load 各自心跳源、条目末字节各自 ServerList（恰证 A-5 同机制）。伴随帧构造点仍在 VM（静态不可恢复），家系参照源均无此帧 ⇒ MUDevs 自有 | 剩**真客户端 strip-ff01 行为 A/B**（e2e_r2 代理 `--strip-ff01` 已备）：受厂商客户端启动崩溃带阻断，人工执行——若剥帧后列表→选服→登录不受影响即可定案「客户端容错、该帧纯装饰」 |
| 台账 P3 尾差（2 件，登记即可） | ~~B-23 残留~~ **已闭合（2026-11-06 施工轮，见 §〇）**：首读失败分流 `(CSocketManager::ServerAcceptThread,715)` 已落码 + 台架 `DisconnectAuditLines` 第 4 类断言绿。**D-13**：热重载后服务器 online「复燃」日志形状与原生不同（纯日志，重载保心跳是 D-17 有意登记的连带）；**A-19**：LauncherSwitch 仍证据不足挂账（34 号 §7.1 明令不许清零），**但 2026-11-06 两路收窄**——①静态：脱壳镜像字符串面钉死它属 **MuDevs 授权身份簇**（`dump/ConnectServerU.exe` 0x1c320 紧邻 `CustomerName`/`ConnectServerInfo` 段名/`CustomerHardwareId`/`ServerSerial`/`www.MuDevs.com`/`PREMIUM` + GUI 标题格式串 `[MuDevs:%s] ConnectServer (QueueSize : %d) [%s]`@0x1c348），与 JS 链键簇（`JoinServerAddress/Port`@0x1c3a8..）分离；②活体：三臂 A/B/C（缺省/=1/=0，各 150s，假 JS accept-hold + 授权中继 1234→1235）**零可观察差异**——窗口标题三臂同为 `[MuDevs:PREMIUM] ConnectServer (QueueSize : 0) [www.MuDevs.com]`（顺带证明授权簇字面量确被运行期消费）、JS 拨号三臂同为恰 1 次、LOG 同形（仅端口行异）、无早退 ⇒ **34 号 §7.2 的「是否门控 ::s 拨号时机」假设在可观测层面被否定**；键语义若存在只能活在 VM 授权链内部（无可观察面） | ~~B-23 要做 = 首读 catch 分流~~ 已做；D-13 维持登记；A-19 维持登记（证据见 `build/cs-a19-launcherswitch-20261106/`：探针 `a19_ab_probe.py` + `a19_ab_summary.json` + 三臂 log_copy） |

## 三、接受差异与决策边界

- **保留登记（有意分歧/加严，代码或 ini 已注明）**：E-08 UseControlIP=0 时 ban 表保持武装；E-09/B-04/A-12 MaxIpConnection clamp [1,10000]（原生 0=全拒陷阱，**S13 亦同**——总账旧述「S13 `MaxIpConnection==0` 不限制」已被 S13 源码证伪，`IpManager.cpp:29,33` 两分支均全拒，2026-11-04 拍板按此更正）；A-13 双布尔语义并存；A-17 ini 模板填编译期默认值；A-27 PACKET_LOG 独立目录；D-17 热重载保留面；D-18 `RequireJoinServerForList` 为重写发明开关（原生无此键；旧述「复合效应」已过时——=0 时 F4 06/F4 03 同豁已闭合并带断言 `SelfTest.JoinLink.cs:141`，2026-11-06 销案）；A-07 崩溃转储面（原生 MiniDump/GUI 配套，重写无头化由 WER 承载，S9.5/S12/S13 三季同有 → 统一按代际演进+有意不复刻，2026-11-06 五处口径归一）；E-14/E-15 BannedIpList.txt 运营扩展、GUI 面不复刻；B-17/B-18 原生越界读怪癖以确定性拒绝替代；IOCP 队列/WSARecv 投递失败不能直接映射 await 模型；**D9③/N4-A-07**（won't-fix，`C2ShortFrameNoBan` 断言）：C2 声明尺寸落在 `[3,headerSize)` 时重写打原生取值域外的 `[1] Size:3` + 537 关线，原生为 333 硬封 + 3B 截断帧派发（原生同样关线，分歧只在审计行/ban 型/截断帧，34 号 C2 M2 裁定）。
- **低优先级差异**：listen backlog 与原生 5 不同；默认 INI 相对程序目录而非 CWD；具名错误日志、A8 不可达分支/死字段；GS 心跳四项统计存而不读；同步日志仍可能阻塞单个 UDP 任务；测试纯函数与生产梯子重复。
- **跨季差异账（旧季有而 S21 原生无，不进缺口分母）**：S12 失配自动更新帧（→ `C1 A8` 等价复刻）、白名单 IP 豁免反洪水与全局清零（→ 每槽窗口逐字对齐）、`TLog` 256MB 分卷（→ 按日换档不追）；S13 受理即发 init 帧（→ greeting 等价）、心跳 7 字段含 IsGoldServer（→ 16B 帧对齐）、`MaxIpConnection==0` 全拒（→ 与原生同，见上行更正）；S12 XML 列表（→ `ServerList.dat` 文本，跨代配置格式不判差）；**S9.5 补登记（2026-11-04 拍板）**：新闻帧（IGCN 0xFA 族，唯一客户端可见可搬运面，可选增强）、宽松门形状（0x05 任意作答/F4 03·06 无门/空列表断连——**禁止当对齐参照回迁**）、XML 列表（同 S12 条）。
- **GUI 附属面随 GUI 有意不移植**：BANNED_IP 文件 = GUI Save IPS 导出面、原生无加载器；GUI Allow IP 与 E-13 同函数 ⇒ 由 E-13 + 手动 ban 文件承接；`ConnectServerODBC`/授权键为沿袭或既定不移植。
- 既定策略与职责差异见手册 §七/§八；跨服 server code、地址源、名单和换服票据查 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md)；旧「CS 不拨 JS、列表 fail-open」已过期。

## 四、验证与复跑

仓库根目录（PowerShell）：

```powershell
dotnet build S21-ConnectServer/tests/MuServer.ConnectServer.Tests.csproj -c Release
dotnet S21-ConnectServer/tests/bin/Release/net8.0/win-x64/MuServer.ConnectServer.Tests.dll --self-test
dotnet S21-ConnectServer/tests/bin/Release/net8.0/win-x64/MuServer.ConnectServer.Tests.dll --integration-test
dotnet run --project Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj -c Release -- --cs35 build/cs-current/cross-server
```

生产 DLL 的测试参数退出 2，必须使用独立测试入口。跨服 `--cs35` 是指定场景台架，不是整套真实客户端链。候选生成用 `S21-ConnectServer/tools/prepare_repair37_release.ps1`（无参 = 生成候选，`-Check` = 校验，`-Deploy` = 部署；**必须用 PS7 `pwsh` 跑——Windows PowerShell 5.1 无 `[IO.Path]::GetRelativePath` 必败**；repair37 起闲置守卫按「部署根内进程 + 部署端口」收窄，仓库并行台架的同名进程不再误伤中止）。`verify_repair35_deployed.py` 会临时启动子进程，不能代替新候选发布验收；部署快照是落盘事实，候选生成后源码再变化须重新比较产物与 manifest。

**隔离输出的二段式纪律（2026-11-06 实测钉死）**：`-p:BaseOutputPath=bin/<轮次>/` 隔离跑 tests 时，tests csproj 的 `CopyServerRuntime` target 固定从 `src/bin/Release/net8.0/win-x64/`（默认路径）拷 `ConnectServer.Rewrite.*` 覆盖 ProjectReference 的隔离产物——所以**生产 .cs 有改动后必须先按默认路径重建 src**（`dotnet build S21-ConnectServer/src/MuServer.ConnectServer.csproj -c Release`，无常驻实例锁时 0 警 0 错），再编 tests；跳过第一步则自检跑的是旧生产二进制（症状：SelfTest 层新断言生效、生产层新行为无效，二者错位）。`src/bin` 被常驻实例锁死（MSB3021）时才退回纯隔离方案，但须意识到该方案此时验不到新生产码。

## 五、文档与证据

| 入口 | 用途 |
|---|---|
| 本文 | 当前功能、开放缺口与复跑方式（唯一现状册） |
| [协议面取证](ConnectServer_协议面取证_2026-09-28.md) | 布局、原生地址、定案语义、多赛季矩阵 §八 |
| [main.devs 参数](main.devs_连接参数定位_2026-10-23.md) | 算法、偏移、历史配置与客户端待验条件 |
| [取证/](取证/) | 7 册原生成证：AntiDDos、准入门、回帧布局、运行期抓帧、授权链、槽位与热重载、version.dat 与 A8 正文（+ 配置与日志面台账） |
| [缺口台账/](缺口台账/) | 117 条台账（CS-A..E.md+JSON）、34 号现值与 C1/C2 裁决（verbatim）、前轮审计归档（28~34 号合并+闭合账）、键面 tsv、探针存档 |
| [多季对照/](多季对照/) | 四季逐函数对比（S9.5/S12/S13/MuEmu，00-总览与方法为裁定册）+ cs-multiseason 三件（S16-S12/S13-S9.5/MuEmu-CS 含 cs-multi 附录，过期结论已加覆盖注记） |
| [函数对照/](函数对照/) | 93 函数逐函数中文注释底稿（2026-10-20 冻结快照；2026-11-06 自库外 `_函数对照表/S21-ConnectServer/` 整夹迁入，A-5 等现值以本总账为准） |
| git 历史 / `build/cs-repair36/`、`build/cs-repair37/` | 修复归档（2026-10-31 重写轮退役）与部署快照、备份回滚、实机捕获件；repair37 = 2026-11-05 A-5 部署轮（候选/manifest/备份回滚） |
| `build/cs-a5-live-20261105/` | 2026-11-05 施工轮现场：`longrun/halfopen_log.txt`+`dial_log.txt`（原生 timer 长跑 4h）、`companion_compare.json`（伴随帧 wire 对照）、客户端启动崩溃带诊断（截图/WER 引用）；探针脚本 `longrun_halfopen.py`/`longrun_dial.py`/`companion_compare.py` |
