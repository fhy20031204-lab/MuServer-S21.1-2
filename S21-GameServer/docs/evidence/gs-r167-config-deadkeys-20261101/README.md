# R167 · S21 GS 两组「配置键」缺口结案取证（2026-11-01）

> **本文是什么**：总账 G-45 A④「配置键两组」从「未落」改判为「原版零读者死键，不立项」的**一手取证**。
> **本文不是什么**：不登记进度（→ `GS缺口总账_2026-10-25.md` G-45 行）、不复制代码。
> **取数形态**：全部为 `dump/unpacked_GameServer.exe` 的**离线字节面**（PE 段表自解析），
> 不经 IDA 会话 ⇒ 与 `ida_db` 的可用性无关，可重跑。

## 一、结论

| 键 | 原生读点 | 落地槽 | 读者数 | 部署件 | 判决 |
|---|---|---|---|---|---|
| `PersonalShopMuunTaxSwitch` | `sub_14044FB10` @`0x1404506BC` | `cfg+0xEFE0` | **0**（1 条引用 = 写入侧） | Common.dat **无此键**（本仓 + 一键端） | 死键 |
| `PersonalShopMuunTaxValue` | `sub_14044FB10` @`0x1404506DC` | `cfg+0xEFE4` | **0**（1 条引用 = 写入侧） | 同上 | 死键 |
| `PersonalShopMuunTaxType` | `sub_14044FB10` @`0x1404506FC` | `cfg+0xEFE8` | **0**（1 条 = 写入侧；另一条 `0x1401EEC6C` 是 `call rel32` 的错位命中） | 同上 | 死键 |
| `HWIDEventEntryLimit` | `sub_140440320` @`0x14044152F` | **`+0x670C`（PathInfo 路径槽）** | **0**（1 条 = 写入侧） | Path.dat **无此键**；两棵树均无 `HWIDEventEntryLimit.txt` | 死键（且**不是整数键**） |

★ 三键读取还被授权门包住：`0x1404506A1 mov edx,0x99 / lea rcx,&unk_14468BC40 / call sub_1404E2140`
→ `0x1404506B2 cmp al,1 / jne 0x140450716` ⇒ **门号 153 不开时三次读取整段跳过**。

## 二、方法学自证（为什么「零读者」敢下结论）

判据 = **32 位位移面扫描**：把整个镜像按 `[任意基址寄存器 + disp32]` 的 disp 字段逐字节匹配。
- 该法**与基址寄存器无关**，因此不会漏「换个寄存器读同一槽」。
- 对照定标（`r167_control_slots_personalcode_maxpacket.txt`）：
  - `PersonalCodeCheck` `+0xEE84` → **15 条**引用（14 读 + 1 写）✔
  - `MaxPacketPerSecond` `+0xEF54` → **2 条**（1 读 + 1 写）✔
  ⇒ 方法能分出「活槽」与「死槽」，死槽结论不是扫描失效。

⚠ **已知假阳性类型**：`E8 rel32`（`call`）的 rel32 高 16 位常为 `00 00`，会让 `0xEFxx` 一类 disp 在
**指令中间**命中（本例 `0x1401EEC6C`）。判读时必须回看 `pre` 字节是否落在指令边界上
（`r167_dis_muuntax_gate.txt` 的 40 条反汇编即用于此）。

## 三、工件清单

| 文件 | 内容 |
|---|---|
| `r167_common_dat_slot_map.txt` | `sub_14044FB10` 的**键 → 配置槽**全表（60+ 行，含 `PersonalCodeCheck`/`MaxPacketPerSecond` 等定标项） |
| `r167_muuntax_slot_disp_scan.txt` | `0xEFE0/0xEFE4/0xEFE8` 的 disp32 全镜像引用（含上述假阳性） |
| `r167_hwid_pathslot_disp_scan.txt` | `0x670C` 的 disp32 全镜像引用 |
| `r167_control_slots_personalcode_maxpacket.txt` | 两个活槽的定标引用 |
| `r167_strref_muuntaxvalue.txt` · `r167_strref_hwid.txt` | 键串地址 → RIP 引用点（含 `lpDefault` 串 `HWIDEventEntryLimit.txt`） |
| `r167_dis_muuntax_gate.txt` | `0x140450670` 起 40 条反汇编（授权门 + 三次读取） |
| `r167_dis_hwid_pathslot.txt` | `0x140441500` 起 22 条反汇编（`lea r9,[rbx+0x670C]` 槽位归属） |
| `r167_sub_1404AF330_gobjsearchduplicateitem.c` | 0x22 拾取门的**整对象全容器**扫描体（G-42 同源前置） |
| `r167_dis_0x22_dup_gate.txt` | 0x140396570 处的拒因串引用（`gObjSearchDuplicateItem failed`） |
| `r167b_config_base_lea_site.txt` | 配置对象基址 `0x1444C54F0` 的两处 `lea rcx` 站点（`sub_14043B540` 包装 → `sub_14044FB10`） |
| `r167b_hwid_loader_caller_scan.txt` | PathInfo 装载器 `sub_140440320` 的三路调用扫描（rel32 / 间接 / abs64 **全 0**） |
| `r167b_antihack_switch_globals.txt` | 三个 AntiHack 开关的命名全局（`0x1444D439C/43A0/43A4`）引用面 |
| `r167b_antihack_movedistance_named_global.txt` | `AntihackOnMoveDistanceX` 的**双路对照**：disp 面 1 条（写入侧）vs 命名全局 `dword_1444D43AC` 2 条 .text 读点 |
| `r167b_questwindows_missing_file.txt` | `CustomQuestWindows` 键 + 两棵 `Data\Custom\` 清单（**都没有** `QuestWindows.xml`） |

## 四、复现命令

```powershell
cd E:\MU单机\S20S21服务端逆向
python .ida-mcp\_r167_dispref.py 0xEFE0 0xEFE4 0xEFE8
python .ida-mcp\_r167_dispref.py 0x670C
python .ida-mcp\_r167_dispref.py 0xEE84 0xEF54      # 定标
python .ida-mcp\_r167_slotmap.py 0x14044FB10 0x140450800
python .ida-mcp\_r167_strref.py "PersonalShopMuunTaxValue"
python .ida-mcp\_r167_strref.py "HWIDEventEntryLimit"
```

## 五、对本仓的影响

1. **不新增功能**：三键在原生无读者 ⇒ 按仓规「不凭族名补实现」，只登记。
2. **`GameServerConfig.HWIDEventEntryLimit`** 是把**路径键**误读成整数的自造键 ⇒ 属性注释已就地订正
   （「原生无对应整数键、恒无消费者」），保留只为部署兼容。
3. 总账 G-45 A④ 与 §〇-3 的「④ 未落」措辞**已作废**，改为「已结案」。

## 六、★ R167b 三条口径订正（首轮结论的自我纠错，必读）

### 6.1 配置基址 = `0x1444C54F0`，因此「零读者」必须双路取证

`sub_14043B540(rcx)` 只是 `sub_14044FB10(rcx)` 的包装；两处调用点（`0x14035E1B9` / `0x14035FFFE`）
的 `lea rcx,[rip+…]` 都解析到 **`0x1444C54F0`**，`case 0x800E..0x8012` 的 `Reload*` 分派也传它。

⇒ **同一配置槽有两条寻址路**：装载器写 `[reg+disp]`，读者常改走「基址+disp 的命名全局」RIP 直取。
本轮实测反例：`AntihackOnMoveDistanceX` 的槽 `+0xEEBC` 在 disp 面只有 **1 条**（写入侧），
而命名全局 `dword_1444D43AC`（= `0x1444C54F0 + 0xEEBC`）有 **2 条 .text 读点**，都在 `sub_14041CED0`。
**只扫 disp 会把活槽判成死槽。**

⇒ 本册口径改为：**disp 面 + 命名全局面双向都空** 才允许写「零读者」。
据此复核首轮三行：
- `PersonalShopMuunTaxSwitch/Value/Type`（`+0xEFE0/EFE4/EFE8` → 命名全局 `0x1444D44D0/D44D4/D44D8`）：
  **两路都空** ⇒ 死键结论**成立**。
- `HWIDEventEntryLimit`：**降级为未定** —— 它是 PathInfo 路径槽，而路径表基址无法解析
  （装载器 `sub_140440320` 三路调用扫描全 0，见 `r167b_hwid_loader_caller_scan.txt`），
  命名全局那一面**无法排除**。
- `AntihackGlobalAnnounceCheater/DisconnectCharacter/BanCharacter`（`0x1444D439C/43A0/43A4`）：
  **两路都空** ⇒ .text 内确实不读，真执行面只能在 `.themida`/`.boot` 受保护段。

### 6.2 `AntihackMoveDistance` 的「回退支未建模」是陈旧账

总账 G-30 原写「`AntiHackManager.cs:230` 只有正向判」。代码优先复核：`HandleWalkInsideActionGate`
已有**三道门 + 违例 `SnapBackToCurrentPosition`**（合成 `C1 0A 10 ⟨x⟩ 0 ⟨y⟩ 0 0 0 0` 回 `HandlePosition`），
对应原版 `sub_14041CED0` 的 `goto LABEL_10` → `sub_1404B2A40`（清旧格 bit2 / 置新格 bit2 /
写 `obj+382/+384` / 以服务端坐标回放 0x10）。**该行已按代码改判。**

### 6.3 G-45 A② QuestWindows：装载器已落，**卡在部署件缺失**

`CustomQuestWindows` 键在两棵 `Path.dat` 里都在，但 `Data\Custom\` 两侧都没有 `QuestWindows.xml`
（本仓只有 `CustomJewel.txt`；一键端 24 件里没有该件）⇒ 落码也只有空表。
XML 形状已按 `sub_14042C7F0` 提取（6 元素名 + 36 属性名、`Enable` 的 `'1'/T/y` 真值口径），
装载器与台架 7 条已在仓内；**代码侧仍缺** `C1 12 xx` DS 握手、`F4/28` 6B 回帧、4 个 Lua 访问器。

## 七、附带的第二笔定性：0x22 的 `gObjSearchDuplicateItem failed` 不是「漏接线」

同一轮顺手把 G-45 A① 最后一条串的前置定死：

- 拒因点 = `sub_140395E60` @`0x140396570`，条件 = `sub_1404AF330(obj) == 0`。
- `sub_1404AF330` = **整对象全容器**扫描：239 背包（`obj+1176`）→ 32（`obj+1288`）→ 103（`obj+1320`），
  三段都按 `槽+6 <= 0x2BFF` 过 `sub_1404AF180`（重复即 `goto LABEL_67` 返回 0）；
  再走 Gremory 四类（`obj+3920 + 8*n`，`[GetGremoryCaseTypeRange]` 定 50/150 与过期槽跳过）
  与 `obj+5192` 的 1584B 记录族。
- ⇒ 本仓只建模了 239 背包段 ⇒ **只接背包段就与原生不等价**；该门与 G-42 的 5 段容器**同根同批**，
  不能按「0x23/0x24/交易三腿已接 ⇒ 平移一条」处理。总账 G-45 A① 与 G-42 两行已互相加注。
