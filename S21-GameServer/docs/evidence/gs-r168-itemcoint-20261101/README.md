# R168 · S21 GS ItemCoint（物品计价货币）链路取证（2026-11-01）

> **本文是什么**：S21 `MakeCoint` / `ItemCointValue*` 串族的**一手取证**与落码边界。2026-11-01 多赛季订正：S20 的 `0x1402FE490` 已有 `DGCommandMakeCointRecv` 同族，不能把整个 ItemCoint 系统称为 S21 独有；S21 请求/配置增量需分开比较。
> **本文不是什么**：不登记进度（→ `GS缺口总账_2026-10-25.md` §1.4 / G-45 A⑤）、不复制代码。
> **取数形态**：离线伪码快照（`ida_pseudo/GameServer_pseudo`）+ PE 段表自解析的调用/引用扫描，
> 不经 IDA 会话。

## 一、两个原生函数（已全文复刻）

| 函数 | 角色 | 伪码 |
|---|---|---|
| `sub_140313D10` | 请求侧：客户端「把 coint 换成物品」→ 五道门 → 48B DEVS 上行 DS | `r168_sub_140313D10_makecoint_request.c` |
| `sub_140313F60` | 回帧侧：`CItemCointValue::DGCommandMakeCointRecv` → 四段会话校验 → 结果码三分支 | `r168_sub_140313F60_makecoint_recv.c` |

调用点（`r168_callers.txt`）：
- 请求侧 ← `sub_140319C30` @`0x14031AAC1`（内层 handler 表；客户端帧头尚未定，见 §四）。
- 回帧侧 ← `sub_1403423F0` @`0x140342BBF` = DS 分派器 `case 0xF` → 内层 `case 4`。

## 二、上行 48B 帧（逐字节）

原版在栈上拼一个 48 字节结构再交 `sub_1404CA2E0(qword_144829228, …)`：

| 偏移 | 值 / 来源 |
|---|---|
| `[0]` | `0x38`（DEVS marker；伪码局部名 `n56` 是**值 56 = 0x38**，不是长度） |
| `[1..4]` | `48`（i32 LE；伪码 `n48 = 48`） |
| `[5]` | `0xF9`（DEVS 常量，与 `GameProtocol.DevsConstant` 同值） |
| `[6]` | `0x04`（sub） |
| `[8]` | `0x0F`（head） |
| `[0x0A..0x0B]` | 对象号 u16（`*obj`） |
| `[0x0C..0x17]` | 账号 12B（`obj+0x83`） |
| `[0x18..0x1F]` | 句柄 i64（`obj+8`） |
| `[0x20..0x2A]` | 角色名 11B（`obj+0x8E`） |
| `[0x2C..0x2F]` | coint 数量 i32（`sub_140319870` 的返回值） |

⚠ **易错点**：`0x38` 是 marker 不是长度；长度域是 `[1..4]` 的 `48`。台架 `SelfTestItemCoint`
用「48B / len 48 / sub 04 / head 0F」四条钉住，正是为了防这个误读。

## 三、请求五门与回帧三分支

请求（顺序不可换，`ItemCointFlow.EvaluateMakeRequest`）：
1. 授权门 `sub_1404E2140(&unk_14468BC40, 45)` ∧ `ItemCointValueEnabledCreate != 0`；否则**整段跳过、不回帧**。
2. 交易态 `(*(u32*)(obj+1164) & 3) != 0 && (… & 0xFFC0) == 0x40` ⇒ 消息 **730**。
3. 数量 `< 1` ⇒ 消息 **731**。
4. 数量 `> ItemCointValueMaxCoint` ⇒ 消息 **732**（`%d`）。注意原版是严格 `>`，等于上限放行。
5. `sub_140390F50(…, 1, 1)` 返回 0（背包无空格）⇒ 消息 **733**。

回帧（`[0x20]`）：
- `0` ⇒ 消息 **734** `[Coin] Coint (%d) created`（`%d` = `[0x24]`）+ 原版同支发一件 `ItemCointValueItemIndex` 物品；
- `1` ⇒ 消息 **735** `Internal Error`；
- `2` ⇒ 消息 **736** `[Coin] Insufficient coins`；
- 其余 ⇒ **静默**（原版三分支都不命中）。

语言原文见 `r168_lang_coin_messages.txt`（`Data\Lang\English.xml` 的 729..737，两棵树同字节）；
命令词取证见 `r169_lang_command_section.txt` + `r169_case61_dispatch.txt`（`<Command>` ID 61 = `/coint`）。

## 四、未闭边界（如实登记）

1. **「发一件 coint 物品」未接**：依赖 `sub_14034CF90` 的 22 参数物品生成器 + `ItemCointValueItemIndex`
   的部署值 —— 本仓与一键端的 `GameServerInfo - Custom.dat` **都没有该键** ⇒ 取原版第三参 `0`
   （`CustomInfoTable.ItemCointValueItemIndex` 已按此建模）。**不伪造已发物品。**
2. **DS 侧整族未验**（跨服）：落库、累计、上限与 `Insufficient coins` 判定都在 DataServer。
   已写入 `文档/跨服联动缺陷台账_2026-10-26.md` §13.7 的 ItemCoint 行。
3. ~~客户端请求帧头未定~~ **已结案（R169）：它不是 CG 帧，是聊天命令** ——
   `sub_14041AED0`（聊天）→ `sub_140319C30` 的 `case 61` → `sub_140313D10`；
   命令词 = `Data\Lang\English.xml` 的 `<Command><Msg ID="61" Text="/coint" />`
   （两棵树同字节；同 ID 在 `<Message>` 段也有 729 = `/coint` 供命令清单展示）。
   数量取实参第 0 词 `atoi`（`sub_140319870`）；背包空格门 = `sub_140390F50`
   ⇒ `InventoryGrid.CanFit(1,1,InventoryLevel)`。本仓已按 `Tag.Coint` 接成**玩家命令**。
4. `ItemCointValueEnabledSell / EnabledCreate / EnableLog` 三个开关在 `.text` 内**零读者**
   （`r168_itemcoint_config_slots.txt`：`0x1444D4D50/D54/D5C` 均只有数据段自指），
   只有 `ItemCointValueItemIndex`（5 个读点）与 `ItemCointValueMaxCoint`（1 个读点）是活槽。
   ⚠ `EnabledCreate` 的**唯一**读点就在本链路的授权门里（`sub_140313D10` 的 `dword_1444D4D54`），
   而它被 disp 面扫描捕到 —— 说明「命名全局」这条路只对**被 RIP 直取**的槽成立。

## 五、复现命令

```powershell
cd E:\MU单机\S20S21服务端逆向
python .ida-mcp\_r167_callscan.py 0x140313D10 0x140313F60
python .ida-mcp\_r167_callscan.py 0x1444D4D4C 0x1444D4D50 0x1444D4D54 0x1444D4D58 0x1444D4D5C
python .ida-mcp\_r167_dis.py 0x140342BB0 10
python .ida-mcp\_r167_dis.py 0x14031AAB4 10
```

台架：`dotnet run --project S21-GameServer/src/MuServer.GameServer.csproj -c Release -- --self-test`
（`SelfTestItemCoint` 26 条）。
