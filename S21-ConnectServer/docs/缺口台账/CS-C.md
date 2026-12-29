# CS-C lane 结论：0x05 版本闸门 / C1 A8 公告 / HWID 帧解析 / main.devs

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。
> ★ **2026-11-06 现值横幅**：本页判定为 2026-10-24 快照，条目现值一律以 [前轮审计归档 §一](前轮审计归档_28至34号_2026-11-04.md) + [总账 §一/§二](../ConnectServer_现状与功能对照.md) 为准；本页已知过期行（勿按本页下结论）：C-13（主侧半边已闭合，剩原生活体未证）、C-15（探针已取数，收口见归档 §1.5）。

> 对照对象：`dump/ConnectServerU.exe`（伪码 `.ida-mcp/_cs/0x140004b90.c` 等） × `S21-ConnectServer/src/`
> 判定口径：只判职责与结构（字段顺序/语义/分段加密结构），码值/偏移/变量名不算差异；不臆造。
> 日期：2026-10-24 · 工具调用预算内完成（读伪码 5 份 + 主侧 4 份 + cs_fn 检索 3 轮）

## 一、一页结论

**15 条判定：一致 13 / 有差 1 / 证据不足 1 / 缺失 0 / 加严 0 / 未复刻 0。P0 = 0，P1 = 0。**

原版 `sub_140004B90`（131 行）是整个版本面的唯一业务函数，主侧 `ClientSession.HandleVersionCheckAsync` +
`VersionMismatchFrame` 与其**逐条件同构**：

1. **0x05 门**：原生整个比较体包在 `if (a1[1] == 6)` 内，其他长度 `return result` 静默不回帧
   （含 C2——其 raw[1] 是长度高字节，健全帧恒 0）。主侧 `raw[1]==6` 门 + `raw[1]!=6` 显式 return，
   连"C2 高长度字节=6 的怪帧也放行比较"这一原生怪癖都照搬（帧起点语义，与头类型无关）。
2. **比较位**：原生 `sscanf(g_VersionText, "%u.%u.%u", &v25,&v24,&v23)` 先于长度门执行，
   比较 `a1[3..5]`；主侧 `raw[3..5]` vs `ParseVersion()`，同序。
3. **匹配回帧**：原生 4B `C1 04 02 01`（int 16909505）；主侧同四字节。
4. **A8 信封**：`C1 A8 05 ver[3]` + 四段 XOR `{FC,CF,AB}`（100/20/20/20，**键相位每段从 0 重启**）+
   帧内 106..107 两字节**明文 u16LE**（FTPPort 不进任何 XOR 循环）；总长 168 回读 `byte[1]=0xA8`。
   主侧 `s_segments` + `frame[6+offset+i]^=key[i%3]` + TryBuild 长度校验，SelfTest 含
   "连续相位假设必败"判别断言（seg3 偏移 122，122%3==2，是唯一能区分两种假设的段）。
5. **A8 正文**：原生 = ini 五键经 VM init 写入全局 `0x14062B9C8..0x14062BA74`
   （HostURL[100] / FTPPort u16LE 明文 / FTPLogin[20] / FTPPasswd[20] / VersionFile[20]，
   有界拷贝+强制 NUL，运行期实测闭合）。该区间在 `.data` BSS 尾、**装载为 0、无文件背书**、
   已恢复 `.text` 内零写点 ⇒ 主侧"不发明帧、要活体 hex（VersionMismatchBodyHex）或五键回退"的姿态
   **正确**；且实测已证正文=五键值，故 `BuildBody` 回退可 1:1 复现原生默认行为。
6. **HWID 帧**：原生 `sub==0xFF` 门 + 74B XOR `{FD,48,FF}` + C 串 + 正则
   `^[0-9A-F]{8}(-[0-9A-F]{8}){7}$`（模式串在 `sub_140004E80:95` 实证，30 字符）；
   失败落点 `sub_140001920(..., 4, "CGHardwareIdRecv", 0x162)`。主侧
   `TryDecodeHardwareId` + 静态 Regex + `NoteViolation(HardBanType, "CGHardwareIdRecv", 354)`，
   354=0x162 逐位对齐。
7. **main.devs**：CS 二进制**零引用**（`--str main.devs` 0 命中、`--grep 0xDA` 0 命中）——
   它是客户端侧启动配置，主侧只有文档、无代码，口径正确。
8. **version.dat**：服务端**从不打开**（字面量零代码引用；唯一读原语 `CMemScript::Load` 的唯一调用者是
   `ServerList.dat` 加载器）；`VersionFile` 只是 A8 尾 20B 的文件名。主侧同样只透传。

## 二、覆盖表

| ID | 项 | 原生锚点 | 主侧锚点 | 状态 | 级别 |
|---|---|---|---|---|---|
| C-01 | 0x05 帧长门 raw[1]==6，错长静默 | 0x140004B90.c:42/128 | ClientSession.cs:355/366-376 | 一致 | — |
| C-02 | 比较位 raw[3..5] vs sscanf 三元组 | 0x140004B90.c:41/46/67-70 | ClientSession.cs:356-358 | 一致 | — |
| C-03 | 匹配回帧 C1 04 02 01（4B） | 0x140004B90.c:48-51/127 | ClientSession.cs:362 | 一致 | — |
| C-04 | A8 信封：四段 XOR 相位重启 + 2B 明文孤岛 | 0x140004B90.c:64-65/74-75/84-122 | VersionMismatchFrame.cs:37-46/79-104 | 一致 | — |
| C-05 | A8 正文五字段来源/顺序/截断 | 0x140004B90.c:55-73 | VersionMismatchFrame.cs:59-76 | 一致 | — |
| C-06 | 正文静态不可得 ⇒ 不发明帧姿态 | 0x140004B90.c:55-73（源全局） | VersionMismatchFrame.cs:21-26；ConnectServerOptions.cs:129-140 | 一致 | — |
| C-07 | 分发器 case 5 传整帧指针 | 0x1400047C0.c:110-111 | ClientSession.cs:256-262/354 | 一致 | — |
| C-08 | HWID 帧解析（0xFF 门+74B XOR+正则） | 0x1400047C0.c:59-85；0x140004E80.c:95 | ClientSession.cs:30-31/287-339 | 一致 | — |
| C-09 | HWID 失败回执 type4/0x162 | 0x1400047C0.c:87-93 | ClientSession.cs:301-310 | 一致 | — |
| C-10 | regex 引擎簇 = std::regex 实现 | 0x140005110/0x140005DC0/0x140009390/0x140005350… | ClientSession.cs:30-31/338 | 一致 | — |
| C-11 | main.devs = 客户端侧，CS 零引用 | --str 0 命中 | docs（无代码） | 一致 | — |
| C-12 | ServerList 地址下发机制 + 44405 承载链 | 0x1400047C0.c:112-163 | ClientSession.cs:441-534；ConnectServerOptions.cs:11 | 一致 | — |
| C-13 | Version 未配置：原生回 A8(1.05.91) vs 主侧只日志 | 0x140004B90.c:41 | ClientSession.cs:343-348 | **有差** | P2 |
| C-14 | version.dat 不打开，只传文件名 | §1.1-1.3 取证 | ConnectServerOptions.cs:82-86 | 一致 | — |
| C-15 | FTPPort >65535 回绕/截断语义 | VM 内未证 | ConnectServerOptions.cs:209 | 证据不足 | P3 |

## 三、P0/P1/P2 缺口逐条

**P0：无。P1：无。**

### P2-1（唯一行为差异，有意）：C-13 Version 键未配置时的闸门行为

- 原生：ini 无 `Version` 键/为空 ⇒ `GetPrivateProfileString` 返回缺省 `"1.05.91"` ⇒ 帧头 `01 05 5B`
  ⇒ 与真实客户端几乎必不符 ⇒ 回 168B A8（实测双向验证）。
- 主侧：`Version` 空 ⇒ 只打 `version check ignored` 日志，不回帧。
- 处置：**不得按 §5.1 默认值"修正"主侧**——照抄原生会把该私服所有客户端拦在自动更新告知上。
  需 1:1 保真时在 ini 显式写 `Version = 1.05.91`（CS-version.dat与A8正文取证.md §7.1 已裁定，
  ConnectServerOptions.cs:127 已注明）。

### P3-1：C-15 FTPPort >65535 语义未证

原生 ini→WORD 写入者在 Themida VM 内（atoi/strtoul、回绕/截断均未证，实测只覆盖 2121/21）；
主侧 `Math.Clamp(...,0,65535)`。仅运维填 >65535 非法值时可辨，联调时可补一次抓帧钉死。
按纪律不记缺口。

## 四、对前期取证/任务简报的订正清单（5 条）

1. **任务简报「sub_140009390 疑 version.dat 读取/校验」→ 证伪**。`0x140009390.c` 是
   **std::regex 节点遍历器**（case 1..0x15：字符类/重复/alternation 0xA-0xB/回溯 0x10/capture 0x12，
   `_Xregex_error(12)` 栈深保护，组保存区 `a1+128`），由 regex 匹配器 `sub_140005DC0`（case 0x12/0x10）调用，
   与 version.dat 无任何数据流关系。version.dat "服务端不读"的结论不变（依据是字面量零引用 + 唯一读原语归属）。
2. **任务简报「sub_140005110 = digest 校验」→ 订正**。它是 std::regex 匹配包装器
   （sub_1400058F0 构造 + sub_140005DC0 执行，`n10000000`/`n600` 为 regex 栈限额常量）。
   CS-version.dat与A8正文取证.md §7「摘要校验失败时断连+Type:4」措辞不精确（实为**格式正则校验**），
   但行为结论不变：失败 ⇒ type 4 + 断连 + `[AntiDDos][BannedManualIP][Type:4]` 链。
3. **任务简报「0x140005350/0x1400053D0/0x140005510/0x140005580/0x1400055F0 = HWID 帧小工具族」→ 订正**。
   它们是 **std::regex 对象生命周期助手**（`_InterlockedExchangeAdd` 引用计数释放、`vector<int>`/
   `vector<match>` 释放、匹配状态清理），不是帧工具；全簇只服务 HWID 一个模式。主侧静态编译
   `Regex` 一次复用即等价，无需逐一复刻内部件（C-10 记一致）。
4. **主侧注释沿用过时的「静态 dump 全 0xFF」说法 → 订正**。`VersionMismatchFrame.cs:23` 与
   `ConnectServerOptions.cs:136` 称正文源全局"read as 0xFF in the static dump"；CS-回帧布局取证.md §1.4
   已证明该区间**无文件背书、按 PE 规范装载为 0**，"0xFF" 是按 `offset=RVA` 误读 `.themida` 密文的产物。
   正确表述："`.data` BSS 尾未初始化区，装载为 0，运行期由 ini 加载器（Themida VM）写入"。
   不影响"不发明 body"的姿态判定，但建议后续顺手订正这两处注释。
5. **CS-回帧布局取证.md §1.4「3×24B 记录 + 102B 头块」→ 已被运行期实测订正（本轮再确认）**。
   真实语义是五个 FTP 自动更新字段（20B 数组 + 4B 对齐填充的表象），
   以 CS-version.dat与A8正文取证.md §2.3 + CS-运行期抓帧.md §3.5 为准；主侧 BuildBody 五字段顺序/容量
   与实测逐字节吻合（SelfTest.cs:339-359 用实测值断言）。

## 五、复核方法备注

- 伪码一手复核：`0x140004b90.c` 全 131 行（帧长门/比较/装载 14 条/四个 XOR 循环/发送）、
  `0x1400047c0.c` 全 186 行（分发器 case 1/5/0xF4/默认）、`0x140005110.c`、`0x140005dc0.c`、
  `0x140009390.c`、`cs_fn.py 0x140004E80`（模式串定位）。
- 主侧一手复核：`ClientSession.cs` 全 576 行、`VersionMismatchFrame.cs` 全 108 行、
  `ConnectServerOptions.cs` 全 222 行、`Common/Protocol/src/MuPacketFrame.cs`（Raw 偏移基准）、
  `SelfTest.cs` 相关 6 个断言组。
- 检索：`--str "main\.devs"` 0 命中、`--grep "0xDA"` 0 命中、`--str "0-9A-F"` 命中
  `0x140004E80:95`（模式串 30 字符）。
- 未越界：未引用 `S21/ServerSource`；未 git add/commit；检索用 Grep 工具（排除 bin/obj）。
