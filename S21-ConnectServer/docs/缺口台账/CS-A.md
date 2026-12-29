# CS-A lane · ConnectServer 宿主/启动/配置/ini/日志/控制台/关停 逐功能对照

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。
> ★ **2026-11-06 现值横幅**：本页判定为 2026-10-24 快照，条目现值一律以 [前轮审计归档 §一](前轮审计归档_28至34号_2026-11-04.md) + [总账 §一/§二](../ConnectServer_现状与功能对照.md) 为准；本页已知过期行（勿按本页下结论）：A-06（寿命踢=300s，非 30min）、A-13（已修，JSON 未跟）、A-14（已降 P2：JoinLink 已拨号，剩 CADENCE 登记差）。

- **对照对象**：`dump/ConnectServerU.exe`（Themida 脱壳版）↔ `S21-ConnectServer/src/`
- **本lane 条目**：35 项（A-01～A-35），机器可读版 `CS-A.json`
- **取证口径**：只判职责与结构；ini 键双证据（.rdata 字面量 + 主侧 Options 键）；原版装载器在 .themida 虚拟化区（`cs_fn.py --grep GetPrivateProfile` **0 命中**，已复核），故原版侧以进口表 + 字面量 + 已抽取伪码为准
- **本轮新做的二进制级复核**（不依赖台账）：22 个 ini 键名/段名/ini 路径字面量逐一定位；导入表解析确认仅 `GetPrivateProfileIntA`(0x1234eab)/`GetPrivateProfileStringA`(0x1234ec3)、无 W 版、无 odbc32/wininet/winhttp；`PACKET_LOG` 字面量**全二进制 0 命中**；`.\ConnectServer.ini` 字节级确认（0x1c2b8）

## 一、结论速览

宿主/启动/配置/ini/日志/关停六面中，**ini 键面与日志行格式已基本对齐**（键 22/22 定位、模板键名逐字一致、行格式 HH:MM:SS 无级别+CRLF 一致）；真正未闭合的是**键的用途与落盘结构**：JoinServer 两键读了不拨（P0）、抓包日志不进主 LOG（P1）、ini 模板把随盘留空的五键填了编译期默认（P1）。

## 二、覆盖表（按 verdict 统计）

| 状态 | 条数 | 条目 |
|---|---|---|
| 一致 | 14 | A-01 初始化族/槽池、A-02 启动主体链、A-04 UDP 起听、A-06 30min 寿命踢、A-09 段名唯一、A-10 ini API 语义、A-11 端口/并发/速率键、A-15 ODBC 死键、A-16 版本/更新键读取、A-20 AntiDDosLogs、A-21 DisconnectLog、A-22 ServerList.dat、A-25 LOG 行格式、A-31 关键文案逐字 |
| 有差 | 11 | A-03 listen backlog/线程模型(低)、A-08 ini 路径基准(低)、A-12 MaxIpConnection=0(中)、A-13 布尔门控 ==1 vs !=0(低)、A-14 JoinServer 出站链(高)、A-17 模板缺省值 vs 随盘空串(中)、A-23 扩展键面(低)、A-24 失败诊断行(低)、A-26 跨日滚动(低)、A-27 双槽落盘结构(中)、A-32 关停流程(中) |
| 缺失 | 0 | —（原版日志必需行主侧均已落地，见 A-31） |
| 加严 | 0 | — |
| 未复刻 | 9 | A-05 GUI 窗口/标题/模式灯、A-07 minidump、A-18 授权类键、A-28 Save IPS 导出、A-29 39 项环形缓冲、A-30 控制台回显、A-33 stop.request、A-34 status.json、A-35 CLI 参数面 |
| 证据不足 | 1 | A-19 LauncherSwitch / LauncherWEBZEN_enabledFristConnection（键名在 0x1c320/0x1c548，无静态 xref、不在随盘 ini，行为不可恢复） |

## 三、P0/P1/P2 缺口逐条

### P0

**A-14 JoinServer 键读了不用（出站 TCP 链 ::s）** — 证据：键 0x1c3a8/0x1c3c8→`ConnectServerOptions.cs:199-200` 读入；原生 `CConnection`@0x1400230E0 由 timer 'g' 每 2s 重拨（`sub_14000E690`），失败日志 `[Connection] connect() failed with error: %d`（0x1c100，运行期 32 行 10061 实证）；建链后 `C1 5D 50` 上报 IP+HWID。主侧 `ConnectServer.ini:27-34` 注释自认不拨。
建议：排期补 `::s` 出站链（或至少补重拨失败日志+上报帧），否则"键面对账通过"是误导——F4 03/06 的 `::s!=-1` 门我方恒真只是保住了列表，HWID 上报链仍断。

### P1

1. **A-27 双槽落盘结构** — 原生第二槽是 GUI "Save IPS" 的 BANNED_IP dump（`0x1400043A0:96` 写 `*%s`；`BANNED_IP`@0x1ce60），抓包行（`[0xF4]`/`[DefPack]`/invalid packet）**进主 LOG**；主侧把抓包行进独立 `PACKET_LOG/`（`ServerLog.cs:45-49`）。`PACKET_LOG` 字面量原生 0 命中。影响：按 `^[0-9]{2}:[0-9]{2}:[0-9]{2} \[SocketManager\]` 抓原生日志的 grep/告警规则在主侧主文件失配。建议：保留 PACKET_LOG（结构更优）但文档明示；或加配置让抓包行镜像回主 LOG。
2. **A-17 ini 模板缺省值** — 随盘 ini 对 `Version/VersionFile/HostURL/FTPLogin/FTPPasswd/FTPPort` 全留空，主侧模板 `ConnectServer.ini:54-58` 填编译期默认（192.168.1.2/21/muonline/muonline/version.dat）。分叉点：C1 A8 公告正文五段内容不同（cs-c lane 可观察）。另 `Version` 空=闸关 vs 原生编译期默认 1.05.91（0x1c488）。建议：模板改回空串+注释说明默认值来源，或显式登记为有意差异。
3. **A-32 关停流程** — 原生 GUI 确认（"Are you sure to terminate ConnectServer?" 0x1c5d0）→DestroyWindow→PostQuitMessage→`sub_140010190` 强收尾；主侧 CancelKeyPress/stop.request/--run-for-ms→优雅取消（`Program.cs:49-122`）。双侧均能停服；差异在触发面与无确认。建议：维持现状（无头部署无 GUI），仅在文档登记。
4. **A-12 MaxIpConnection=0** — 原生 0=全拒（准入门取证 §一.3），主侧 clamp 到 1（`ConnectServerOptions.cs:196`）。有意安全偏差，建议保留但在 ini 注释外置顶警示。
5. **A-13 布尔门控值语义** — 原生 `cmp dword[0x14062B990/0x14062B998],1`（恰 1 才开），主侧 `!=0`（`IniDocument.cs:140-141`）。ini 写 2 时行为分叉；常规 0/1 不可观察。建议：`GetBoolean` 改 `==1`（UseControlIP 的 0=放开语义不受影响，其判据是 0 短路）。

### P2

- A-03 listen backlog：原生 5 vs 主侧 `MaxIpConnection*4`（=80）（`ConnectServerHost.cs:182`）；仅 SYN 积压可观察。
- A-24 失败诊断行：原生 8+3 条具名 `failed with error: %d`，主侧并成 `Fatal: <异常>`（`Program.cs:65`）；建议最低对齐 bind/listen 两条。
- A-26 跨日滚动：原生按日重开文件，主侧启动时定名；跨零点运行才可观察。
- A-08 ini 路径基准：CWD vs AppContext.BaseDirectory（`Program.cs:27`）；非 exe 目录启动时可观察。
- A-23 扩展键面 7 键：默认保真，仅 BannedIpListPath/AntiDdosAutoBan 置位时产生原生没有的状态。

## 四、对前期取证文档的订正清单（6 条）

1. **台账 §四"双槽"结构描述有误** → 第二槽不是抓包日志，是 GUI Save IPS 的 BANNED_IP dump（`0x1400043A0:96` 写 `*%s` 到槽 1；`PACKET_LOG` 全二进制 0 命中）。"抓包行进主 LOG"半句正确，但"双槽=LOG/PACKET_LOG"的暗示错（A-27）。
2. **台账 §2.1 #1 横幅判"缺失（控制台侧）"不准** → 载体是 GUI 窗口标题（`SetWindowTextA`，WndProc WM_TIMER 101），原生无控制台输出，应判 未复刻（A-05）。
3. **tsv 第 31 行"命名不一致"口径偏轻** → 实为路径解析基准差异（CWD vs exe 目录），改判 有差（低）（A-08）。
4. **台账 §1.3 默认值表缺一项差异登记** → "模板填编译期默认 vs 随盘 ini 留空"未记为差异，本轮补记并判 有差（中）（A-17）。
5. **LauncherSwitch / LauncherWEBZEN_enabledFristConnection 定性升级** → 从"未实现（作用未取证）"改为 证据不足：键名在（0x1c320/0x1c548）但加载器虚拟化+不在随盘 ini，行为不可恢复；若补须保留 `Frist` 拼写（A-19）。
6. **补记级别参数** → `[SocketManager] Server started at port [%d]` 原生调用为 `sub_1400118A0(0,...)`（level=0，`0x14000FE80:112`），失败行为 level=1；级别只进环形缓冲不进文件，不影响行格式，台账未记（A-03/A-31）。

**复核维持的结论**（未过期）：22 键字面量全部在位且与 tsv 一致；ANSI-only ini 读取（无 W 版、无 Write*Profile）；`ServerList.dat` 非 ini 键（§1.2）；授权服地址无 ini 可配（§1.5a）；§3.2 v10"日志文案全部已落地"抽核 5 条成立；§3.1"必须补的键全部落地"（VersionFile/DisconnectLog/AntiDDosLogs）确认在位。
