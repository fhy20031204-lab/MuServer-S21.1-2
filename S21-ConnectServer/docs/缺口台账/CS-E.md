# CS-E lane 结论：AntiDDos / 准入门 / 断连审计 / HWID 语义 / 每 IP 并发

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。
> ★ **2026-11-06 现值横幅**：本页判定为 2026-10-24 快照，条目现值一律以 [前轮审计归档 §一](前轮审计归档_28至34号_2026-11-04.md) + [总账 §一/§二](../ConnectServer_现状与功能对照.md) 为准；本页已知过期行（勿按本页下结论）：E-12（93B 帧经 GATE-JS-01 闭合）、E-13（已落码随 db9f7c9，SelfTest.Repair36 回归绿）。

> 对照对象：`dump/ConnectServerU.exe` 伪码 × `S21-ConnectServer/src/`
> 一手复核函数：`0x140001920` / `0x1400013F0` / `0x140001B10` / `0x140001CB0` / `0x140002CF0` /
> `0x140010280` / `0x140010900` / `0x140010C20` / `0x14000DC40` / `0x14000DF50` / `0x140001000` /
> `0x140001090` / `0x140002050` / `0x1400043A0` / `0x140003E20` / `0x14000E910` / `0x14000EA60`（均全文）
> 前期取证（已逐条复核）：`CS-AntiDDos取证.md`、`CS-准入门取证.md` · 日期：2026-10-24
> 第二轮（team-lead 补面清单五问）：全库 4643 函数 grep/callers 扫描，补 ::Block 增减点闭环、
> 1920 语义全表、断连点全表、HWID 登记对 map 影响、名单加载器存否 —— 结论合并入 E-01..E-17

## 一、一页结论

**17 条判定：一致 11 / 有差 3 / 未复刻 3 / 缺失 0 / 加严 0 / 证据不足 0。P0 = 0，P1 = 0，P2 = 1，P3 = 5。**

原版 CS 的 AntiDDos 全部收敛在 **7 个核心函数**里，主侧 `AntiDdosGuard` + `ConnectServerHost` 与其逐条件同构：

1. **双层表**：封禁表 `qword_14062BBE8`（0x88B 节点：key=完整 IPv4 串 / +64 ip16 / +80 累计 ConetCnt /
   +88 HWID / +120 Tick / +124 Strike / +128 enabledType；init `0x140001000`）与并发表 `::Block`
   （0x58B：+32 key / +64 ip16 / +80 当前并发数；init `0x140001090`）**互不同源**；主侧 `PerIpRecord` +
   `_ipCounts` 两字典分离，字段逐一对应。GUI `DialogFunc` 的显示串反向钉死全部字段偏移。
2. **准入链 fnCondition**（全文 72 行）：`UseControlIP` 总开关（0 = CF_ACCEPT 全放行，**放开而非收紧**）→
   封禁表 `type==4` 拒 → 并发 `count < MaxIpConnection`（**严格 <**；limit=0 ⇒ 全拒）。主侧同构。
3. **梯子 sub_1400013F0**：首见自插 `count=1` 直接放行（不耗 strike，插入助手 `0x140002050` 按 100B
   字面量建整节点）；`type==4` 拒；`(count<5||type!=0) && (type!=0||++strike<5)` → `count++` 放行；
   否则 `type=4` 拒 —— **第 6 次连接才封**（SelfTest.cs:253 钉死）。
4. **enabledType {0,1,2,3,4} 全矩阵**：0=未登记 / 1=HWID 已登记 / 2=手动解封 / 3=软封 / 4=硬封。
   只有 4 在 accept 层拒；3 断当次但重连走梯子可放行（触顶升 4）。`sub_140001920` 无条件覆盖
   （1/2 可被降级）+ 内嵌断连 + BA990 日志；**未命中 IP = no-op**（不插不断不打）。
5. **五个违规写入点**：DataRecv 301/333（type 4）、353/368（type 3）、CGHardwareIdRecv 354（type 4），
   file:line+type 逐点对齐（0x12D=301、0x14D=333、0x161=353、0x170=368、0x162=354）。
6. **限速窗**：每连接 1s 定窗（槽 +100/+104），`++count >= word_14062BA78`（实机 15）→ type 3 + 断。
7. **断连审计 sub_140010900**：加锁 → closesocket → 并发表 -- → 清槽 → HWID←"none" →
   `[SocketManager][Disconnect] (%s,%d)`（BA998=DisconnectLog 门，默认关）；**不碰封禁表**。
   **7 个调用点**全表见 E-17（含超时清扫 0x493E0=300s，主侧阈值逐位一致）。
8. **HWID 登记 sub_140001CB0**：守卫 `type==0 && HWID 空` ⇒ 写 HWID、type=1、93B 授权帧、日志；
   **不动 count/strike/tick ⇒ 注册 HWID 不洗白连接计数**；type=1 的真实效果是跳过 strike 检查。
9. **10000 槽池**：原生偷槽（先复用断开>10s 最旧槽）vs 主侧 `Count<10000`，净效果一致。
10. **名单加载器不存在**：原版无 ban 文件、无 AllowableIpList、无任何 IP 名单读入（唯一 CMemScript
    使用 = ServerList.dat）；GUI「Save IPS」= 把 type∈{3,4} 以 `*IP` 写日志通道（按天切分文件）。
    主侧 `BannedIpList.txt` 是运营扩展。

## 二、覆盖表

| ID | 项 | 原生锚点 | 主侧锚点 | 状态 | 级别 |
|---|---|---|---|---|---|
| E-01 | 双层表结构（封禁 0x88B / 并发 0x58B）+ 双 init | 0x140001000 / 0x140001090 / 0x1400043A0.c:48-55 | AntiDdosGuard.cs:12-41；ConnectServerHost.cs:36 | 一致 | — |
| E-02 | fnCondition 准入链（开关→type4 拒→并发限额严格<） | 0x140010C20.c:19-71 | ConnectServerHost.cs:243-262 | 一致 | — |
| E-03 | 自动封禁梯子（首见免梯、第 6 连封、插入助手 0x140002050） | 0x1400013F0.c:64-90/180-248 | AntiDdosGuard.cs:191-250/313-331；SelfTest.cs:240-272 | 一致 | — |
| E-04 | enabledType 全矩阵 + 1920 全语义（覆盖/断连/日志/no-op） | 0x140001920.c:117-121；0x1400013F0.c:180-248 | AntiDdosGuard.cs:76-83/284-294 | 一致 | — |
| E-05 | 五违规点 301/333/353/368/354 + type | 0x140010280.c:42/67/134/153；0x1400047C0.c:87 | ClientSession.cs:102/202/228/239/306 | 一致 | — |
| E-06 | 白名单 + 1s 定窗限速（>=15 → type3） | 0x140010280.c:112-159 | ClientSession.cs:213-243/413-439 | 一致 | — |
| E-07 | 断连审计本体（清槽/HWID←none/并发--/审计行） | 0x140010900.c:19-60 | ConnectServerHost.cs:458-466/609-624 | 一致 | — |
| E-08 | UseControlIP=0：原生全短路（含违规断连失效）vs 主侧 ban 表仍 armed | 0x140010C20.c:19-20；0x140001920.c:117 | ConnectServerHost.cs:243-257 | **有差** | P3 |
| E-09 | MaxIpConnection=0：原生全拒 vs 主侧 clamp 0→1 | 0x140010C20.c:67-70 | ConnectServerOptions.cs:17-27/196 | **有差** | P3 |
| E-10 | 并发计数生命周期（init/握手 ++/断线 --归零删） | 0x14000DC40.c；0x14000DF50.c；0x140002CF0.c:57 | ConnectServerHost.cs:301-311/618-623 | 一致 | — |
| E-11 | HWID 登记守卫/写字段/type1/不重置计数/日志 | 0x140001CB0.c:134-167 | ConnectServerHost.cs:569-574；AntiDdosGuard.cs:257-277 | 一致 | — |
| E-12 | 93B 授权链帧 C1 5D 50+ip16+hwid74 未复刻 | 0x140001CB0.c:148-162 | ConnectServerHost.cs:561-567 | **未复刻** | P3 |
| E-13 | 0x05 路径 type2 放行副作用（BA994==1） | 0x140004B90.c:44-45；0x140001B10.c:104-106 | ClientSession.cs:341-402（无） | **未复刻** | P2 |
| E-14 | 原版无 ban 文件加载面（含全库扫描证据）；主侧 BannedIpList.txt 扩展 | 0x14000E910/EA60/ED70；0x1400043A0.c:118-135 | AntiDdosGuard.cs:105-185 | **有差** | P3 |
| E-15 | GUI 面板面（dump/Save IPS/Allow IP）无 GUI | 0x1400043A0.c:48-55/118-135 | AntiDdosGuard.cs:270-276/296-309 | **未复刻** | P3 |
| E-16 | 10000 槽池 + 偷槽逻辑 | 0x140010DD0；0x140002CF0.c:19-27 | ConnectServerHost.cs:27/287-299 | 一致 | — |
| E-17 | 断连调用点全表 7 处 + 超时清扫 300s（阈值逐位一致） | 0x140003E20.c:145-149；0x140010740/0x140010A50/0x140010DD0/0x140011050 | ConnectServerHost.cs:31/502-533 | 一致 | — |

## 三、P0/P1/P2 缺口逐条

**P0：无。P1：无。**

### P2-1：E-13 0x05 版本路径的 type-2 放行副作用未复刻

- 原生 `sub_140004B90` 在 `if (a1[1]==6)` 内、版本比较**之前**：`if (dword_14062B994 == 1)
  sub_140001B10(&slot IP)` → `*(node+128) = 2`（手工放行，**永久豁免自动封禁梯子**）。
- `sub_140001B10` 全文已复核：命中即写 type=2，未命中 no-op，**不断连、不清 count/strike、不删节点**；
  其两个调用者 = GUI Allow IP 按钮 + 上述 0x05 门内分支。
- 主侧 `HandleVersionCheckAsync` 无任何 IP 放行/type 2 写入。
- 影响面：`dword_14062B994` 只读无写、取值与 ini 键名均未证（VM 初始化器）。若实测为 1，
  原生客户端发一次 0x05 即永久豁免；主侧只能靠 0x01 FF HWID 登记（type 1）获得同等豁免。
- 保真建议：需要 1:1 时在 0x05 门内、比较前补 type=2 放行，**先抓运行期值证开关状态**再落码。

### P3（5 条，全部有意且已在代码/ini 注明）

1. **E-08** UseControlIP=0 时主侧 ban 表仍 armed（原生整体短路，连违规断连都失效）——刻意"关闸不关封禁"。
2. **E-09** MaxIpConnection=0：原生全拒，主侧 clamp [1,10000]（0→1）——刻意避开"开闸不设限就全拒"坑。
3. **E-12** 93B 授权链帧未复刻——对端是 MuDevs 许可链（Themida VM dialer），私服无此对端。
4. **E-14** 主侧 BannedIpList.txt 是运营扩展（原生无 ban 文件、无加载面、重启即清空）。
5. **E-15** GUI 面板面未复刻——两条 dump 文案（含原生错拼 ConetCnt）已复刻进 verbose 日志。

## 四、对前期取证的订正清单（4 条）

1. **CS-准入门取证.md §2.2「第 5 次连接即置 state=4」措辞不精确** → 逐句复核 `0x1400013F0` 伪码：
   第 5 次连接被**放行**（count 4→5、strike→4），**第 6 次**（count 已达 5 且 type==0）才置 4 拒绝。
   CS-AntiDDos取证.md §1.7「第 6 次连接」正确；主侧 SelfTest.cs:253 注释与原生一致。
2. **CS-准入门取证.md §六-5「未找到 sub_140001920 以 a4=3 调用的位置」→ 已找到**：
   `0x140010280.c:134-140`（非法 head/subhead，0x161）与 `:153-159`（包速率超限，0x170）两处均为 a4=3。
3. **CS-AntiDDos取证.md §1.2「dword_14062B990 无 ini 键名」→ 补充订正**：键名可从 `.rdata` 键面取得
   （unlicense exe `0x18068` = `AntiDDosLogs`；加载器仍在 VM 内故赋值链未证，但键面存在）。
   主侧 `AntiDDosLogs`（兼容旧拼 `AntiDdosLog`）读法正确，ini:78 已落键。
4. **CS-AntiDDos取证.md §1.4 / CS-version.dat与A8正文取证.md §2.4 把 0x140004B90 的 BA994==1 分支
   描述为"JoinServer 回包触发"→ 错**：`--callers 0x140004B90` 唯一调用者是 `0x1400047C0` case 5
   （客户端 0x05 版本帧），与 JoinServer 无关。

## 四·补、对主侧代码的订正建议（1 条，不影响判定）

1. **`AntiDdosGuard.cs:253-255` 注释 "the record becomes type 1, which exempts it from the auto-ban
   ladder" 措辞不精确** → 原生 `sub_1400013F0` 中 type=1 并不豁免梯子：`(count<5||type!=0)` 与
   `(type!=0||++strike<5)` 两条件在 type!=0 时都短路为真，**count 仍自增、只是不消耗 strike**。
   建议改为 "which skips strike accounting (ConnectionCount still increments)"。行为本身与主侧
   `EvaluateLadder` 逐条件同构，无功能差异。

## 五、复核方法备注

- 原生伪码一手复核（全文级）：`0x140001920`、`0x1400013F0`、`0x140001B10`、`0x140001CB0`、
  `0x140002CF0`、`0x140010280`、`0x140010900`、`0x140010C20`、`0x14000DC40`、`0x14000DF50`、
  `0x140001000`、`0x140001090`、`0x140002050`、`0x1400043A0`、`0x140003E20`、`0x14000E910`、`0x14000EA60`。
- 第二轮全库扫描（4643 函数）：`::Block` 语义接触点仅 2 函数（14000dc40/14000df50，另有 init 140001090）；
  封禁表接触点 6 函数（1000/13f0/1920/1b10/1cb0/2050）；`--callers` 全覆盖验证入口唯一性；
  `::Block`/名单/文件 API 字符串扫描证伪外部加载面。
- 主侧一手复核：`AntiDdosGuard.cs` 全 332 行、`ConnectServerHost.cs` 准入/断连/HWID/IdleSweep 段、
  `ClientSession.cs` 违规落点、`ConnectServerOptions.cs` 键面与 clamp、`SelfTest.cs`、`ConnectServer.ini`。
- 未越界：未引用 `S21/ServerSource`；未 git add/commit；只写 `CS-E.json` / `CS-E.md` 两个文件。
