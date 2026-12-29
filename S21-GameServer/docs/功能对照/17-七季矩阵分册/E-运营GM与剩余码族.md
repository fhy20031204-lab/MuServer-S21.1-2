# E · 运营 / GM / 剩余码族 · 七季矩阵

> 口径：`00-矩阵口径.md`（2026-10-24）。S21 原版与主侧两列直接引用 `game/GS-功能面补完-2026-10-24/E-成长战斗任务与运营.md`（GM §2.4、运营 §2.5）与 `A-协议入口与系统码族.md`（§2.1/§2.1b/§2.2），本册不重挖 S21。
> 只读研究，未改任何源码；IGCN-ChatServer 在本册全部 `—`。

---

## 一、一句话结论

**七季里 S16 与 S12 并列最全（各 4 个 `●`），S16 综合最值得搬：GM 有聊天 `/` 命令表 + 权限位，商城把 Ruud 币直接做进 CashShop，剩余码族有开箱/分解/动作/攻城武器四个真 handler；S12 胜在独立的 `RuudStore` 商店；发奖出口（EventItemBag）S13 的 `LoadEventItemBag` 与 S21 的 XML 命名最同构；离线助手优先照 OpenMU（C# `MuHelper` + `Offline/*`，与主侧同构）。**

---

## 二、矩阵表

| 行ID | 功能（P0/P1） | S21原版 | 主侧重写 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat | 最佳蓝本 | 缺口/说明 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| E1 | GM 命令族（74 tag、聊天 `/` 入口、权限、回帧） | `●` sub_140319C30 782/74case + sub_14041AED0 520 入口 | `◐` GmCommandProtocol.cs:417-519 + GmCommandHandlers.cs:78（零调用；GameServerHost.cs:1105 无 0x00） | `●` GMMng.cpp:57 LoadCommandFile（30+ 命令名） | `●` GMMng.cpp:64 同名 ini 表 | `●` CommandManager.cpp:51/253/429（Commands.txt+code/level 分派） | `●` ChatHandler.cpp:21-42（ChatCommand 表 + AUTHORITY/ADMIN 位） | `◐` Program.cs:411 仅控制台 GM，无聊天 `/` 入口 | `◐` GameLogic/PlugIns/ChatCommands/*（框架在，仅 2 条命令） | `—` | S16 ChatHandler.cpp | 四季都有运行时，但都不是 S21 的 74 tag 表；主侧缺入口而非缺表 |
| E2 | Ruud 商店 / CashShop / BattlePass | `●` 0x140430F80 59 + [ShopRuud] 0x140438050 490 + 商城 40/10,640 + 0x90 | `◐` DS 0xEA/0x18/0x90 齐，GS 零（CharacterAttributes.cs:415 只有币） | `◐` CashShop.cpp:116；Ruud 仅币 DSProtocol.h:192，无店/BattlePass | `●` RuudStore.cpp:24 + CashShop.cpp:117；BattlePass 0hit | `◐` CashShop.cpp:226；Ruud 只 CommandManager.cpp:1069 发币 | `●` RuudSystem.cpp:11 ItemBuyRequest + CashShop.cpp:623（CASH_SHOP_COIN_RUUD） | `◐` CashShop.cs:256 + Character.cs:387（Ruud 仅币，无店/BattlePass） | `○` (CashShop/Ruud/BattlePass, GameLogic 0hit；仅 PacketTwisterOfCashShop) | `—` | S16 CashShop.cpp + RuudSystem.cpp | BattlePass 七季全无；S16 商城与 Ruud 同栈，改动最小 |
| E3 | Gremory / EventItemBag / 活动奖励运行时 | `●` 0x14030B1A0 319 + Data/EventItemBag 413 XML | `◐` EventRewardProtocol.cs:34-38 帧层；无 EventItemBagTable | `●` GremoryCase.cpp:200 + BagManager/EventBag/CommonBag | `●` GremoryCase.cpp:249 + BagManager.cpp:158 | `●` ItemBagManager.cpp:76 LoadEventItemBag + GremoryCase.cpp:57 | `●` ItemBag.cpp:29 Execute/399 GetRandomItem + GremoryCase | `◐` GremoryCase.cs:98/112（无 ItemBag 出口） | `○` (Gremory/EventItemBag/ItemBag, 0hit) | `—` | S13 ItemBagManager + ItemBag + GremoryCase | S13 的 EventItemBag XML 装载与 S21 413 箱同构，roll 在 ItemBag::GetItem |
| E4 | Muun / Artifact / 离线挂机助手 | `●` Muun 41/6,927（0x1403E5870/0x14034B160）+ Helper 串族 | `◐` MuunInfoTable.cs:30 + ItemTable.cs:346 + GameObjectProperties.cs:390，无激活/实体 | `●` MuunSystem.cpp + OfflineLevelling.cpp（模块级） | `●` MuunSystem.cpp + OfflineLevelling.cpp（模块级） | `●` MuunSystem.cpp + Helper.cpp | `●` MuunSystem.cpp:21 + PlayerHelper.cpp:133 | `◐` MuunServices.cs:14 + MuBot.cs:14 | `◐` MuHelper.cs:52 + Offline/OfflinePlayerManager.cs | `—` | OpenMU MuHelper/Offline（助手）+ S13 MuunSystem（Muun） | Artifact 七季全无（S13/S16 0hit）；Muun 深度未逐函数核 |
| E5 | 剩余码族（0xD0/F2、0xF4、0x18、0xCD、0x35、0xB7/B9） | `●` 0x18/0xF4 5sub/0xCD 5sub/0x35/0xB7/B9/0xD0F2 580 | `◐` 0xD0 仅日志 GameServerHost.cs:2934-2944；余 1105 穿透 | `◐` protocol.cpp:12080 CGActionRecv（1/6） | `◐` protocol.cpp:12211 CGActionRecv（1/6） | `◐` Protocol.cpp:1743 + CastleSiegeWeapon.cpp:273/329（2/6） | `◐` PlayerCharacter.cpp:14905 开箱/15202 分解 + CastleSiege.cpp:3401 + Player.cpp:4662 动作（4/6） | `◐` GameServices.cs:2337 COpenBox（1/6；BattleCore 仅枚举 EventServices.cs:251） | `○` (OpenBox/Disassemble/ActionRecv/BattleCore/QuestWindow, 0hit) | `—` | S16 PlayerCharacter.cpp + CastleSiege.cpp | 七季无人凑齐 6 族；S16 覆盖 4 族，F4/CD/B9 全缺 |

### 证据路径缩写

| 缩写 | 绝对路径 |
|---|---|
| S9.5 | `E:/IGCN S21/IGCN-S9.5-完整版/zSources/GameServer` |
| S12 | `E:/IGCN S21/Sources S12/GameServer/GameServer` |
| S13 | `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer` |
| S16 | `E:/IGCN S21/参考-S16-Legend/Game` |
| MuEmu | `E:/IGCN S21/参考-MuEmu-CS/MuEmu` |
| OpenMU | `E:/IGCN S21/参考-OpenMU/src` |
| 主侧 | `S21-GameServer/src`（行号引自 E/A 两册） |

### 计数

| 季 | `●` | `◐` | `○` |
|---|---:|---:|---:|
| S21原版 | 5 | 0 | 0 |
| 主侧 | 0 | 5 | 0 |
| S9.5 | 3 | 2 | 0 |
| S12 | 4 | 1 | 0 |
| S13 | 3 | 2 | 0 |
| S16 | 4 | 1 | 0 |
| MuEmu-CS | 0 | 4 | 1 |
| OpenMU | 0 | 2 | 4 |

---

## 三、最佳蓝本 Top 3

### 总排名

1. **S16（4 `●`，综合第一）**：唯一同时具备「聊天 `/` 命令表 + 权限位」「CashShop 原生 Ruud 币 + Ruud NPC 店」「开箱/分解/动作/攻城武器 4 个剩余族」的一季。
2. **S12（4 `●`）**：GM 命令面与 S16 同强，且有七季唯一的独立 `RuudStore` 商店；剩余码族只到 0x18。
3. **S13（3 `●`）**：EventItemBag 装载最同构 + Muun/Helper 俱全，商城管线偏弱（有 CashShop、无 Ruud 店）。

### 分族选型

| 族 | 首选季 | 文件（2–3） | 为什么 |
|---|---|---|---|
| GM / 运营命令 | **S16** | `S16:ChatHandler.cpp:21-42`；`S16:ChatHandler.cpp:9`（表尺寸/权限）；`S13:CommandManager.cpp:51/253`（备选） | S16 把「命令词 → 函数指针 → AUTHORITY_CODE/ADMIN_FLAG」做成静态表，正好补主侧 `GameServerHost.cs:1105` 缺的 0x00 聊天入口与权限门；S13 的 `Commands.txt + code/level` 适合做主侧 `GmCommandProtocol` 的配置外置。 |
| 商城 / Ruud / CashShop | **S16** | `S16:RuudSystem.cpp:11`；`S16:CashShop.cpp:623`；`S16:ClientPacket.h:1930` | Ruud 走 NPC 店 `ItemBuyRequest`（鉴权/窗口/金币/发物全链），CashShop 直接把 `CASH_SHOP_COIN_RUUD` 作为币种，一套扣款发物可同时覆盖 S21 的 0xF6/0x31 与 0x18；S12 的 `RuudStore.cpp:24` 只做目录装载，交易需另接。 |
| 发奖 / EventItemBag / Gremory | **S13** | `S13:ItemBagManager.cpp:76`（LoadEventItemBag）；`S13:ItemBag.cpp`（GetItem/roll）；`S13:GremoryCase.cpp:57/152` | `LoadEventItemBag` 直接按 `EventItemBag/<name>.xml` 装载并按 ItemIndex/MonsterClass/SpecialValue 三路 `GetItem`，与 S21 `Data/EventItemBag/` 413 箱同构；S16 `ItemBag.cpp:29 Execute/399 GetRandomItem` 可作 roll 语义对照。 |
| 助手 / Muun / 离线 | **OpenMU**（助手）+ **S13**（Muun） | `OpenMU:GameLogic/MuHelper/MuHelper.cs:52`；`OpenMU:GameLogic/Offline/OfflinePlayerManager.cs`；`S13:Helper.cpp`；`S13:MuunSystem.cpp` | 主侧是 C#，OpenMU 的 `TryStartAsync/StopAsync + IMuHelperStatusUpdatePlugIn + OfflinePlayer` 可直接映射为宿主循环与回帧；Muun 只有 C++ 季有实体（S13 `MuunSystem.cpp`），OpenMU/MuEmu 都无 Muun 作战实体。 |
| 剩余码族 | **S16** | `S16:PlayerCharacter.cpp:14905`（OpenBox）；`S16:PlayerCharacter.cpp:15202`（Disassemble）；`S16:CastleSiege.cpp:3401`；`S16:Player.cpp:4662`（Action） | 开箱带个人商店/交易/授权/背包满/上限门，和 S21 0xD0/F2 的 CGOpenBoxRecv 语义最接近；分解有独立 `ITEM_DISASSEMBLE` 结构与结果帧；动作与攻城武器也各有入口，一季凑齐 4/6。 |

---

## 四、仍待证

1. **S9.5 / S12 的 Muun 只到模块级**：仅确认 `MuunSystem.cpp` 存在，未抽 `Ride/Summon/Attack` 行号；若只有装载，E4 应降 `◐`。
2. **S16 Muun 深度未证**：`MuunSystem.cpp:21` 起只见 `Load/LoadOption/LoadEnergy/LoadExchange/IsMuunItem`，未证召唤实体与作战；E4 的 `●` 实际由 `PlayerHelper.cpp:133` 支撑。
3. **S12 `RuudStore` 购买函数未逐行**：仅见 `LoadFile`（:24）与目录结构，`Buy` 分支/扣款/回帧未读；E2 的 `●` 依赖 CashShop 与 Ruud 目录两侧。
4. **0xB9 城主纹章七季未检索**：本册未对 `GuildMark/0xB9` 做第二组关键词，E5 各季的 `◐` 未把该子码计入。
5. **S9.5 / S12 的 0xB7 攻城武器未证**：只核了 S13 `CastleSiegeWeapon.cpp` 与 S16 `CastleSiege.cpp:3401`。
6. **E5 的 `0xF4`（物品发布/QuestWindows）与 `0xCD`（BattleCore）七季 0hit**：检索词 `ItemPublish/QuestWindows/BattleCoreReq`，MuEmu 仅 `EventInventoryType.BattleCore` 枚举，不算实现。
7. **S9.5 / S12 的 0xD0/F2 开箱未单独检索**：E5 两季按 `◐`（仅 0x18）计，未证其是否存在 OpenBox 变体。
8. **本册无 `?` 格**；上述 1–3 为「模块级/单侧」弱证据格，复核后可能下调为 `◐`。
