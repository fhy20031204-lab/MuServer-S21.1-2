# DS-H1 · CLoginChainHandlers.cs 8 项帧语义修复记录

修复：2026-10-24 · lane H1 · **只改** `S21-DataServer/src/Handlers/CLoginChainHandlers.cs`（未动任何其它源文件，未跑构建——主控统一构建）。

原版真值源：`.ida-mcp/_disp_1400296e0.c`（主分发器 IDA 全量 case 体）、`reverse-artifacts/analysis_outputs/ds_all_functions.c`（FUN_140013aa0 / FUN_14001b470 / FUN_14001b2c0）、`_f1_funcs.json`（sub_140013AA0 / sub_14001B2C0 函数体）。

---

## 修 1 · 0x17/00 HelperData 读（560B）−10 位移

- **原版布局**（_disp L1713-1742，回帧常量 1507328=0x00170000、`[1..4]=560`）：回显 [10..22]/[24..42]；`BYTE11(v558[2])`=帧**[43]**=result（有行 0 / 无行·SQL 失败 1）；`(&v558[2]+12, 0x200)`=帧**[44..555]**=Data 512B（无行 memset 0xFF）。
- **修前**：`WriteEchoToPayload` 相对写 —— result@resp[33]、blob@resp[34..545]，整帧提前 10 字节上线（GS 读到的 result 实为 blob[9]）。
- **修后**（CLoginChainHandlers.cs:90-118）：全长 560B 帧 + `WriteEcho` 绝对偏移 —— result@**[43]**（:96/:107）、Data@**[44..555]**（:97/:108-109）。

## 修 2 · 0x24 SNSData 读（304B）−10 位移

- **原版布局**（_disp L2521-2562，常量 2359296=0x00240000、总长 304）：result@**[43]**、Data 256B@**[44..299]**（无行 FF×256）；**[300..303]** 原版未写（golden 恒 FF 栈值，照抄）。
- **修前**：同构 −10（result@33、blob@34..289、尾 FF@290..293）。
- **修后**（:145-172）：result@**[43]**（:150/:162）、256B@**[44..299]**（:151/:163-164）、尾 FF@**[300..303]**（:152）。

## 修 3 · 0x26/00 EventInventory 读（848B）−10 位移

- **原版布局**（_disp L2566-2620，总长 848）：Items 800B@v574（`rsp+1E0B` = 帧+0x2B）= 帧**[43..842]**；无行 memset 0xFF、列缺失 memset 0。
- **修前**：resp[33..832]，整体 −10。
- **修后**（:201-218）：FF@**[43..842]**（:205）、有行 clear+copy@**[43]**（:215-216）。

## 修 4 · 0x27/00 MuunInventory 读（2624B）−10 位移

- **原版布局**（_disp L2669-2726，总长 2624）：Items 2575B@v581（`rsp+21AB` = 帧+0x2B）= 帧**[43..2617]**；无行 FF。
- **修前**：resp[33..2607]，整体 −10。
- **修后**（:328-345）：FF@**[43..2617]**（:332）、有行 clear+copy@**[43]**（:342-343）。

## 修 5 · 0x12/20 BombHunt 选择读（66B）——回帧 sub 0x00→0x20 + 绝对偏移

- **原版布局**（sub_140013AA0，`local_62=0x120020` → **[6]=0x20**；总长 0x42=66）：[10..11]=req[32..33] 串号回显；result@**[12]**（默认 1，有行 0）；Score u16@**[14..15]**（atoi 截 u16，**列缺失=0xFFFF**）；GameState@**[16]**（**列缺失=0xFF**）；TileState 48B@**[17..64]**（strncpy_s 0x30/0x2F）。
- **修前**：result/GameState 写 resp[2]/[6]、Score@resp[4..5] —— 全落帧头区被 `SendFrameAsDevsAsync` 重写吞掉；回帧 sub 误发 0x00（GS 按 sub 分流认不出）；`AsSpan(7,48).Clear()` 清错区（帧头+回显+result）。
- **修后**（:703-749）：result@**[12]**（:708/:719/:746）、Score@**[14..15]**（:721-723，u16 截断+列缺失 0xFFFF）、GameState@**[16]**（:724-726，列缺失 0xFF）、TileState@**[17..64]**（:735-737，Clear 同步订正到 17..64）、发送 sub=**0x20**（:748）。

## 修 6 · 0xBC/12 狩猎记录 UserOpen 读——吞帧 → 有行回 20B

- **原版布局**（_disp L4578-4614，常量 12320786=0x00BC0012、总长 20，LABEL_669 单播回请求方）：`WZ_HuntingRecordInfoUserOpenLoad %I64d`（实参=req[40..47] i64）后 `SQLFetch != 100`（有行）⇒ 回 20B：**[10]=1**、**[12..15]=req[32..35]**、**[16]=(byte)atoi(UserOpen 列)**（按列名 stricmp 搜索，找不到 → v405=-1 → 0xFF；`_8_[16]=v405` 只落低字节）；**EXEC 失败/无行不回包**（原版 break）。
- **修前**：键已注册（DataServerHost.cs:565）但 `HandleAsync` 无分支，纯吞帧。
- **修后**（分支 :818-822，实现 :939-981）：`EXEC WZ_HuntingRecordInfoUserOpenLoad ?` → `ReadAsync` 命中才组 20B 帧：[10]=1（:967）、[12..15]=req[32..35]（:966）、[16]=(byte)value（:968，GetOrdinal 大小写不敏感同 stricmp；列缺失=-1→0xFF；NULL/非数字=0 atoi 近似）；无行/异常只落日志不回包。

## 修 7 · 0x70 离线数据 map 写侧——吞帧 → 内存 map 插入

- **原版布局**（case 0x70 内联 _disp L3679-3693 + `sub_14001B470` 插入 + `sub_14001B2C0` 查找，无 SQL 无回包）：
  - 查找 key = req[32..] 起 C 字符串；**miss 才插入**（`if (!sub_14001B2C0(...))`）。
  - 记录 = `Destination[16]`(rsp+3F8) + `v555`(rsp+408) + `v556`(rsp+418) **连续 40B**：[0..10]=Name(req[32..42]，strcpy_s 11B 余量清零) · [11..21]=Account(req[12..22]，11B) · [22..23]=栈垃圾 · [24..31]=req[24..31] · [32..33]=req[10..11](userIndex) · [34..35]=发送方 ServerCode（`WORD2(conn[7])`）· [36..39]=栈垃圾。
  - 值长 40B 钉死双证：map 节点 `malloc(0x68)`=32(树头)+32(std::string 键)+**40(值)**；`sub_14001B2C0` 命中拷出 0x28=40B。**F2 报告"48B 值"系估计，以函数体为准**（0x71 读侧 `value.Length>=36` 判据兼容，0x72 的 `>=48` 分支由读侧 lane 对齐）。
- **修前**：CLoginNotifyHandler(0x70) 纯吞帧，0x71 删除/0x72 查询的命中链恒失效。
- **修后**（分支 :823-827，实现 :983-1013）：写 `COfflineDataMapHandler.OfflineMap`（`ConcurrentDictionary<string,byte[]>`，OrdinalIgnoreCase ≡ 原版键小写化），`TryAdd` ≡ 原版 miss 才插入；40B 记录逐字段同上，栈垃圾位→0。**[34..35] 暂存 0**：`ServerConnection`/`GameServerSlotTable` 无反查 ServerCode 的注入面且不能改 DataServerHost.cs —— 与 0x71 读侧"先比低字 userIndex"的现行约定配套（COfflineDataMapHandler 类注释即按此设计），接线后升级全 dword 比较。
- 未改 `CHuntingEtcHandlers.cs`，只调用其既有 `internal static OfflineMap.TryAdd`。

## 修 8 · WriteEchoToPayload 残余调用核对

- 修复后全仓 grep：`WriteEchoToPayload` 仅剩声明（CLoginChainHandlers.cs:33），**零调用方**——4 个调用者（0x17/0x24/0x26/0x27）全部改为 `WriteEcho` 绝对偏移。helper 保留未删（其 payload 相对语义对真正走 `SendFrameAsync` 的新代码仍合法），docstring 已加警示（:29-31）防再误喂 `SendFrameAsDevsAsync`。
- 本文件其余 handler（0x6F/00、0xE5/02、0xF0/00、0xF1/00）上轮 F 轮已修，本轮未动；未做清单外重构。

---

## 自检

- 括号/花括号配平（剔除注释与字符串后）depth=0；6 个 handler 类全仓仅此一处定义，无重复。
- 每处修改均带 `★2026-10-24（H1 修 N）` 中文注释 + 原版证据（函数@地址 / _disp 行号 / 常量值）。
- 未跑构建（按纪律留给主控）。

## 遗留（不阻塞本轮）

1. **0x70 记录 [34..35] ServerCode=0**：需 DataServerHost 把 `GameServerSlotTable` 的连接→ServerCode 反查注入 handler 后补真值（0x71 现行只比低字，不受影响；0x72 帧乙定向的 ServerCode 匹配在读侧 lane 修复时一并考虑）。
2. **0x72 读侧 `value.Length>=48` 分支**读不到 40B 记录（读侧 lane 职责）；40B 为原版真值，勿为迁就读侧而加长记录。
3. `atoi` 语义近似：UserOpen/Score 的非数字串按 0/截断处理，未逐字符模拟 atoi 前缀解析（GS 侧均为数值列，实流不可达）。
