# DS-H4 修复记录（V 轮红队复核 F1–F6 落码）

- 日期：2026-10-24
- 依据：`DS-V-修复红队复核.md` §三 F1–F6；原版真值 `reverse-artifacts\analysis_outputs\ds_all_functions.c`（下称 ds.c，行号均指该文件）
- 改动文件（仅 4 个）：
  - `S21-DataServer\src\WeeklyRollLoops.cs`
  - `S21-DataServer\src\Handlers\CHeartbeatHandler.cs`
  - `S21-DataServer\src\Handlers\CCashShop18Handler.cs`
  - `S21-DataServer\src\Handlers\CMUQuestHandler.cs`
- 未跑构建（按 lane 纪律，主控统一构建）。既有登记偏差（QuestWindows 双逗号、2/29 跳过、开关常开）注释全部保留。

---

## F1（P1）周滚动 nextRoll 锚点年份 1899 → 当前年

- **原版证据**：mktime（thunk_FUN_14341393a）收到的 tm 由 localtime 填充，仅覆写 `min=0`（local_64）、`isdst=-1`（local_48）；`tm_year`（local_54）保持当前年——滚动支显式重算 `local_54 = year - 1900`（ds.c :50225、:57476），随后 `year+1900 ≥ 0x7b2(1970)` 校验（:50212、:57471 一带）也排除 tm_year=-1。
- **修前**：`WeeklyRollLoops.cs:654`（E 轮版）`new DateTime(1899, now.Month, now.Day, now.Hour, 0, now.Second, Local)` —— `WeeklyResetDate`（INSERT 落库 + 0xF2/0xF3 [16..23] 广播）整体偏 ~127 年。
- **修后**：`WeeklyRollLoops.cs:664` `new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, now.Second, Local)`；方法注释 :652-663、类头注释 :30-36 同步改为"当前年锚点（原版 localtime tm_year）+ 2/29 跳过偏差"，:174 兜底注释更新。
- **保留偏差**：2/29 `ArgumentOutOfRangeException ⇒ 返 -1` 跳过本拍（原版 mktime 失败即 abort，自 bug）——登记偏差保留，try/catch 未删。

## F5（P2）日清窗口补 minute≥59

- **原版证据**：三支同构内联同窗：日清 FUN_140044E10 :42864-42868、Labyrinth FUN_140053510 :53948-53952、CustomReward FUN_14001D710 :21079-21083 —— `hour > 22 && min ≥ 0x3b && sec ≥ 0` 才进清理，或 `hour < 1 && min < 1`。核对结论：原版为各自内联但三处逐字相同；主侧三支共用 `IsDailyWindow` ⇒ 一处改全生效。
- **修前**：`WeeklyRollLoops.cs:630-631` `hour >= 23 || (hour < 1 && minute < 1)` —— 23:00-23:58 也放行，清理提前 ≤59 分钟。
- **修后**：`WeeklyRollLoops.cs:636-637` `(hour >= 23 && minute >= 59) || (hour < 1 && minute < 1)`；类头触发窗口描述 :27-28 同步。

## F3（P1）0xF8/39（→3A）应答体行结构 + SP 失败不回帧

- **原版证据**：
  - 行 20B：G_Name 文本区 strncpy_s(dst,9,src,8) 落行 +0..8（≤8 字节+NUL，[9..11]=0，FUN_140009EF0 :7470 一带）、G_Number i32@+12（:7503 一带）、OuccupyObelisk u16@+16（:7526 一带）、ObeliskGroup u16@+18（行 +0x12）；全部**按列名**取；≤5 行。
  - 帧：FUN_140009DB0 :7396-7427 行区 memcpy 进帧 [12..111]、[10]=行数、帧长 0x70=112。
  - 失败门：FUN_140009EF0 SP 执行失败返 0 → FUN_140009DB0 :7391 `(uVar8 & 0xfd) != 0` 不成立 ⇒ **无 send**。
  - 缺列默认（原版）：G_Name 全 0 文本区、G_Number=-1、OO/OG=0xffff；NULL→0（绑定行缓冲零清）。
- **修前**：`CHeartbeatHandler.cs:45-80`（E 轮版）按 SQL 列序读 5×i32——G_Name 字符串列 `Convert.ToInt32` 抛 FormatException ⇒ rows=0 全零体（真库下修复目标症状依旧）；且 catch 后仍回 112B 全零体（E 轮"§四#5 同向"误登记）。
- **修后**：`CHeartbeatHandler.cs:47-112`
  - 行结构：G_Name 按 GBK 字节落 +0..7（+8=NUL，[9..11]=0，:71-76）、G_Number i32@+12（:77-79）、OuccupyObelisk u16@+16（:80-82）、ObeliskGroup u16@+18（:83-85），按列名取（新助具 `OrdByName` :148-154，缺列落原版默认值）；GbkInit.Ensure() :59。
  - SP 执行失败 ⇒ 不回帧：`ok39` 门 :96-110，失败只记日志（注释：SP 失败不回帧（原版 (0&0xfd)!=0 不成立）——2026-10-24 V 轮订正）。
  - 类头 0xF8/0x39 条目 :11-15 同步（旧"5×i32"表述删除，无"§四#5 同向"残留）。

## F2（P2）0x18/10 [92..99] 高 32 位

- **原版证据**：FUN_140015EE0 的 local_47c（帧 +0x5c）64 位计数器：低 32 每白名单命中一行 +1（:15992-15993），高 32 仅在行真正落帧处 +1（LAB_1400165B4 :16160-16161），整 64 位随帧发出。
- **修前**：`CCashShop18Handler.cs:428`（E 轮版）`WriteInt64LittleEndian([92..8], matched.Count)` —— 高 4B 恒 0。
- **修后**：`CCashShop18Handler.cs:436-443` 写入移至行循环后（written 由循环产出）：`WriteInt64LittleEndian(resp.AsSpan(92,8), ((long)written << 32) | matched.Count)`；方法 doc 与类头条目同步。

## F6（P2 微）0x18/85 三币 i64 符号扩展

- **原版证据**：FUN_140016EC0 :16547/:16565/:16580 —— `local_70/68/60 = (longlong)列值(int)`，三币以 i64 落帧 [40..47]/[48..55]/[56..63]，负值高位 0xFF。
- **修前**：`CCashShop18Handler.cs:278-280`（E 轮版）`WriteInt32LittleEndian([40..4]/[48..4]/[56..4])` —— i32 零扩展，负币值高位 0。
- **修后**：`CCashShop18Handler.cs:279-284` `WriteInt64LittleEndian(resp.AsSpan(40,8), (long)wc)`（wp/gp 同式；C# int→long 强转符号扩展恰同原式）；类头 0x85 条目同步为 [40..47]/[48..55]/[56..63] i64。

## F4（P2 微）0x10/40 帧头 [21..23]

- **原版证据**：FUN_14005AC00 :59415-59416 —— 帧头 `*(uint*)(帧+0x12)=CONCAT13(uStack_63,uStack_66)`、`*(ushort*)(帧+0x16)=CONCAT11(local_61,uStack_62)`：uStack_66=req[20..22]、uStack_63/62/61=req[23..25]（与行尾 [21..23] 同源栈区，req[12+k] 回显区）⇒ 帧头 [18..23]=req[20..25] 连续。
- **修前**：`CMUQuestHandler.cs:73-77`（E 轮版）只拷 [18..20]=req[20..22]，[21..23] 恒 0。
- **修后**：`CMUQuestHandler.cs:74-81` 补 `if (b.Length >= 26) Array.Copy(b, 23, resp, 21, 3);`（:81）；类头布局注释同步为 [18..23]=req[20..25] 回显。行尾 [21..23]（P1-9b 已修）未动。

---

## 疑留（本轮未改，超出 F1–F6 清单）

1. **0x18/85 [65] vs [68]**：按 ds.c FUN_140016EC0 栈布局，`local_54 = *(u8)(req+0x24)` 落帧 +0x44=**[68]**（req[36]），当前代码写 `resp[65]=b[36]`（D/E 轮遗留表述"[65]=req[36]（覆盖）"）。V 轮红队未列此项，遵守 lane 清单未动，建议下轮复核裁夺。
2. **0x10/40 [36..39]**（local_54 未初始化栈垃圾 → 主侧恒 0）：已在 V 轮文档"合规漂移（已留痕）"清单中，不属缺陷。

## 构建说明

未跑构建（纪律）。改动均为局部语句替换/新增私有静态方法（`OrdByName`，CHeartbeatHandler.cs:148-154，仅用 BCL），无新依赖、无签名变更。
