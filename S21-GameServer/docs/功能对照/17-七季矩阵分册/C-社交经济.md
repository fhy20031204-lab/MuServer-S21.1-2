# C 册 · 社交 / 经济（交易 / 组队 / 好友邮件黑名单 / 公会联盟公会战匹配 / 个人商店 / 聊天 / 仓库 / 跨服移动）

> 口径见 `00-矩阵口径.md`。**S21 原版**与**主侧重写**两列直接引用 `game/GS-功能面补完-2026-10-24/D-社交经济业务支路.md`（下称 D 册），本轮不重挖。
> 七季各做 1–2 次合并 regex（C1~C8 关键词），`files_with_matches`/`count` 定位候选后只对 1 个文件取行；未逐函数通读。检索日 2026-10-24。
> `IGCN-ChatServer` 仅对 C6 有效，其余行 `—`。

## 一、一句话结论

**七季这一面几乎"全都有"，差别不在有无而在形态**：S9.5/S12/S13/S16/MuEmu-CS **并列 7 个 `●`**；但**唯一同时具备"好友 11 码 + 邮件 7 方法"的是 S16**，其唯一缺项是个人商店（只有公告板 NPC）；对 S21 最"可搬运"的是 **S9.5**——它是 IGCN 同源，`gObjGuildWarProc/Check/End/ItemGive/MasterClose` 五个函数名与 S21 Lua 绑定**逐字相同**，`PersonalStore.cpp` 与 S21 的 0x7C 十一子码同宗。七季**都没有 AntiDup**，该项只能回 S21 原版。

## 二、矩阵表

| 行ID | 功能（P0/P1） | S21原版 | 主侧重写 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat | 最佳蓝本 | 缺口/说明 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| C1 | 交易 5 码 + 32 槽容器 + AntiDup + 取消/掉线回滚 | ● D册#1-6：shard_019 `0x1404E8D00/9B10/77A0/7C40/72C0`·容器`0x1404EAA90`·掉线`0x1404EB2B0`·16 组 AntiDup | ◐ D册：`TradeSession.cs:55` 零 `new`·`TradeAntiDup.cs:286` 零调用·宿主只日志 | ● S9.5:`protocol.cpp:7453/8069/8132`·`user.cpp:21657`（掉线→Cancel） | ● S12:`protocol.cpp:7446/7995/8059`·`user.cpp:21748` | ● S13:`Trade.cpp:106`（CTrade::CGTradeRequestRecv） | ● S16:`PlayerTrade.cpp:9/55`（TradeBegin + BeginTransaction/RollBackTransaction） | ● CS:`Inventory.cs:92/141`（TradeBox=Storage(TradeSize)+TradeOk/TradeOpen）·`GameServices.cs` 89 hit | ● OM:`GameServer/MessageHandler/Trade/`(5 PlugIn)·`RemoteView/Trade/`(11 PlugIn) | — | **S13**（状态机）／**S16**（双人事务回滚） | **32×312B 容器只有 S21 有**（老季是 10~12 格交易窗）；**AntiDup 七季全无**，该项回原版；S9.5/S12 只核到 3 码+掉线取消，第 4/5 码未逐码核 |
| C2 | 组队生命周期 + 0x43 踢人 + 队伍表 + 组队经验 | ● D册#7-13：`0x1404E4860/51F0/44F0/3420`·`dword_146DA3340` 140B·0xEF 7 子码 | ◐ D册：`GameObjectPartyTable.cs:78` 唯一写入者是 SelfTest·0x43 整码缺失 | ● S9.5:`protocol.cpp:8178`（CGPartyRequestRecv）·`PartyClass.cpp`；0x43 未逐码核 | ● S12:`protocol.cpp:8107`·`PartyClass.cpp:10` | ● S13:`Party.cpp:322`（CGPartyRequestRecv）·`PartyMatching` 开关 | ● S16:`Party.cpp`·`PartyMgr.cpp`·`PlayerParty.cpp`·`PartyMatching.cpp:11-296` | ● CS:`Party.cs`·`Network/GameServices/PartyServices.cs`(57) | ● OM:`MessageHandler/Party/`(Request/Response/List/**Kick**) | — | **S16**（生命周期+匹配）／**OpenMU**（踢人） | 只有 **OpenMU 有独立 `PartyKickHandlerPlugIn.cs`**，其余季踢人夹在 member-delete 中；**组队经验分配（General/Special 双表）七季本轮未逐季核**，见 §4 |
| C3 | 好友 / 邮件 / 黑名单 | ● D册#14-21：11 码 `0x14020C520..DAA0`·0x70-73 邮件·0x6E 黑名单 20×13B | ◐ D册：11 码上行通、EXDS 无 `FrameReceived`、0xC0 只组 18B | ◐ S9.5:`EDSProtocol.cpp:2333/2394/2448` 好友链·`DSProtocol.cpp:1783` 选角触发；`Mail/BlockChat` 0 hit | ◐ S12:`EDSProtocol.cpp:2414/2477/2531`·`DSProtocol.cpp:1638` | ◐ S13:`CBlockChatUserSystem.cpp:53/74`（黑名单 GS↔DS 完整）；好友/邮件在 CS 侧不在 GS | ● S16:`Player.h:1172-1179`（FriendMail Request/List/Send/Read/Delete 7 方法）·`Player.cpp:114` 回调·`PlayerFriend.cpp` | ◐ CS:`Friends.cs`(37)；Mail 未定位 | ◐ OM:`MessageHandler/Messenger/`(Add/Delete/Response/ChangeOnlineState/ChatRoomInvitation)+`FriendServer`；无邮件 | — | **S16** | **唯一邮件完整的是 S16**；S21 的邮件串是 `JoinServer Send Mail result`（D册订正），老季是 PlayerDB 直连 → 搬状态机不搬传输；S9.5/S12 邮件/黑名单未见，勿写成"全有" |
| C4 | 公会 / 联盟 / 公会战 / 匹配 | ● D册#22-30：0x50/53/55/51/52/54/57/66·`0x140366650` 公会战·0xED 匹配·`gObjGuildWar*` Lua | ◐ D册：7 条错误/中继同态；`GuildProjection.Enabled=false`；0x38 双向断 | ● S9.5:`user.cpp:22647-22949`（gObjGuildWar*）·`protocol.cpp:21766-22029`（GuildMatching）·`EDSProtocol.cpp:3582-4127`（17 个 GD/DG）·`TUnion.cpp` | ● S12:`user.cpp:22632-22946`·`protocol.cpp:21608-21867`·`EDSProtocol.cpp:3720-4236`·`TUnion.cpp` | ● S13:`CommandManager.cpp:1184/1192`·`Attack.cpp:2569`·`BattleSoccerManager.cpp:246` | ● S16:`Guild.cpp`·`GuildMgr.cpp`·`GuildWar.cpp`·`GuildMatching.cpp:11-296`·`BattleSoccer.cpp:543-551` | ● CS:`Guild.cs`(182)·`Network/GuildServices.cs`(129) | ◐ OM:`MessageHandler/Guild/`(12)·`GameLogic/GuildWar/*`·`GuildServer`；**无公会匹配** | — | **S9.5** | S21 Lua 绑定 `gObjGuildWarProc/Check/End/ItemGive/MasterClose` 与 **S9.5 `user.cpp:22811/22885/22779/22949/22923` 逐字同名** ⇒ 可直接对位；匹配族 S9.5 是 GS 直连 EDS 的 17 个函数，S16 是类化版本 |
| C5 | 个人商店 0x7C | ● D册#31-33：`case 124` 11 子码·`sub_1402798D0`（`+5192` 1584B×20、`+1396`）·DS 0x7C/00-02 | ○ D册：仅 `GameObjectProperties.cs:320-333` 12 偏移；0x7C 穿透丢弃 | ● S9.5:`PersonalStore.cpp`（**383 hit**）·`PersonalStore.h`(74) | ● S12:`PersonalStore.cpp`（308 hit） | ● S13:`CustomStore.cpp:387/439/467`（OnPShopOpen/ItemList/BuyItemRecv，错误码 0-8 全枚举） | ◐ S16:`NpcHandler.cpp:596`（NpcTalkPersonalShopBoard）+`Main.cpp:51` PersonalShop 日志；**无 0x7C 容器** | ● CS:`Network/GameServices/PersonalShopServices.cs`(117)·`Inventory.cs:90/138`（PersonalShop=Storage(TradeSize)） | ○ (PersonalStore/PersonalShop/PShop handler, 0 hit) | — | **S9.5**（首选）／**S13**（错误码最全） | S21 的 0x7C 是 IGCN 同源十一子码，S9.5 `PersonalStore.cpp` 是最可能同构的一份；S13 的 0-8 结果码可直接当验收清单；**S16/OpenMU 不要指望** |
| C6 | 聊天 / whisper / 公告 / 聊天房 | ● D册#34-38：`0x14041AED0`（`/ ~ @ @> $` 前缀）·`0x14041B9E0` whisper·`0x1403EB490` 0x0D | ○ D册：全仓零 0x00/0x02 handler；Lua 公告占位 | ● S9.5:`protocol.cpp:2401`（CGChatWhisperRecv）·`:287` 分派 | ● S12:`protocol.cpp:2542`·**`Notice.cpp:122/158`（CNotice::GCNoticeSend）** | ● S13:`ChatSystem.cpp:45`（WisperChat）/`:357`（MsgSrv）/`:485/:1715` | ● S16:`PlayerChat.cpp:346`（WhisperRequest）·`ChatHandler.cpp`（频道 + `/` 命令表 `:35-36`） | ● CS:`GameServices.cs:194/206/214`（CChatNickname/CChatNumber/CChatWhisper） | ● OM:`ChatMessageHandlerPlugIn`·`WhisperedChatMessageHandlerPlugIn`·`Messenger/ChatRoomInvitationRequest` | ● CHAT:`ChatManager.cs:40/52/62`（Create/Get/PlayerRoom）·`Models/ChatRoom.cs:9`·`ChatServerProtocol.cs`·`ProhibitedWords.cs` | **S12**（公告）／**S16**（频道+whisper）／**CHAT**（聊天房） | 公告 0x0D 只有一个季有独立类：**S12 `Notice.cpp:122`**；S21 聊天房链是 GS→EXDS→ChatServer，**CHAT 列只是单侧**，房间/票据/广播须与 EXDS 0x66/0x74 对位 |
| C7 | 仓库 | ● D册#39：0x81/0x82/0x83·0x24 sFlag=22·DS 0x05/00·30·40 | ○ D册：`HandleItemMove` 仅 sFlag=0，仓库源回 24B 拒绝 | ● S9.5:`protocol.cpp:6267`（开仓门）/`:782`/`:10449`（CGWarehouseMoneyInOut）·`DSProtocol.cpp:2101`（GetWarehouseList） | ● S12:`protocol.cpp:6306/859/10371`·`DSProtocol.cpp:1979` | ● S13:`Warehouse.cpp:138`（CWarehouse::CGWarehouseClose）·`NpcTalk.cpp:1297` | ● S16:`NpcHandler.cpp:223-227`（GetWarehouse()->Open()）·`WarehouseScript.cpp` | ● CS:`GameServices.cs:931-936`（NPCAttributeType.Warehouse→STalk+SWarehouseMoney）/`:1343-1349` | ◐ OM:仅 `OpenWarehouse` 聊天命令 + `MerchantNpc.cs:24` MerchantStorage；未定位等价 0x81/82/83 handler | — | **S13**（独立 CWarehouse）／**S9.5**（`m_ReqWarehouseOpen` 同构） | S21 的 `+?`/`m_ReqWarehouseOpen` 语义与 S9.5 `protocol.cpp:6267-6375` 逐条对应（含"仓库未关不能重开"三条日志）；S16 是 NpcHandler→Warehouse 对象的现代形态 |
| C8 | 跨服移动 0xAF | ● D册#40：`case 175` 3 子码·48B `C1 30`→JS·`JGMapServerMoveAuthRecv 0x1403A2F40` 结果 1/5/8/9/10 | ○ D册：仅常量/族判；**GS 与 JoinServer 两侧都缺** | ● S9.5:`DSProtocol.cpp:1981`（GJSetCharacterInfo `bMapServerMove`）·`protocol.cpp:12998`（CGReqMapMove 门） | ● S12:`DSProtocol.cpp:1853`·`protocol.cpp:12998` 区 | ● S13:`JSProtocol.cpp:133`（JGMapServerMoveRecv）·`:29` 分派 | ● S16:`AuthServer.cpp:242/305/370/445`（PlayerServerMove Request/Result/Auth/AuthResult）·`PlayerCharacter.cpp:6700` | ● CS:`Network/AuthServices.cs:570`（CServerMove）·`MapServerManager.cs:78/104`（CheckMapServerMove/SServerMove） | ◐ OM:`PacketType.cs:153/399` 仅 `ChangeServerAuth=0xB1 //dont need yet--`、`RequestChangeServer=0x99` 枚举，**无 handler** | — | **S16** | **传输不同**：S16 走 AuthServer 三段鉴权，MuEmu-CS 走 MapServerManager，S21 走 JoinServer 48B `C1 30` + JG 回程 ⇒ 只能搬状态机与错误码（1/5/8/9/10），帧要按 S21 重写 |

### 证据路径缩写表

| 缩写 | 全路径 |
|---|---|
| `S9.5:` | `E:/IGCN S21/IGCN-S9.5-完整版/zSources/GameServer/` |
| `S12:` | `E:/IGCN S21/Sources S12/GameServer/GameServer/` |
| `S13:` | `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer/` |
| `S16:` | `E:/IGCN S21/参考-S16-Legend/Game/` |
| `CS:` | `E:/IGCN S21/参考-MuEmu-CS/MuEmu/` |
| `OM:` | `E:/IGCN S21/参考-OpenMU/src/` |
| `CHAT:` | `E:/IGCN S21/参考-IGCN-ChatServer/ChatServer/` |
| `D册` | `_功能面对照/game/GS-功能面补完-2026-10-24/D-社交经济业务支路.md` |

### 计数

| | S21原版 | 主侧 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat |
|---|---|---|---|---|---|---|---|---|---|
| `●` | 8 | 0 | **7** | **7** | **7** | **7** | **7** | 3 | 1 |
| `◐` | 0 | 5 | 1 | 1 | 1 | 1 | 1 | 4 | 0 |
| `○` | 0 | 3 | 0 | 0 | 0 | 0 | 0 | 1 | 0 |

> 主侧 8 行严格端到端可用为 0（与 D 册"soc-eco 0 条玩家可用"一致）；`●` 数最多为 **S9.5/S12/S13/S16/MuEmu-CS 并列 7**，若必须选一季则 **S16**（唯一缺口是 C5，且 C5 有 S9.5/S13 两个强 donor）。

## 三、最佳蓝本 Top 3

### Top1 · S16-Legend —— 覆盖面最全，交易与组队首选

- **交易**：`S16:PlayerTrade.cpp:9/55`。`TradeBegin()` 里 `BeginTransaction()` + 失败时 `RollBackTransaction()`（`:60-73`），**天生就是 S21 缺的"取消/掉线回滚"骨架**；`InterfaceState::Set(..., trade_max_wait_interval)` 正好对应 S21 的 `+1164` 状态字 + 超时。
- **组队**：`S16:Party.cpp`（成员态）、`PartyMgr.cpp`（全局队表，对应 S21 的 `dword_146DA3340` 140B 表）、`PartyMatching.cpp:11-296`（0xEF 七子码：列表/搜索/登记/取消/加入/加入结果/等待表）。**S21 的 `GameObjectPartyTable` 直接照 `PartyMgr` 抄表结构**。
- **好友+邮件**：`S16:Player.h:1172-1179` 七个 `FriendMail*` + `Player.cpp:114` 的回调注册 + `PlayerFriend.cpp`。**七季唯一有完整邮件（列表/发送/已读/删除/结果）的一季**，正对 S21 的 `T_FriendMail` 与 0x70–0x73。
- **为什么排第一**：单季就能同时喂饱 C1/C2/C3 三条 P1 行，且是唯一"好友+邮件"齐的；代价是个人商店要从别季取。

### Top2 · S9.5（S12 为近似副本）—— 与 S21 同源，公会/个人商店/仓库首选

- **公会+联盟+公会战+匹配**：`S9.5:user.cpp:22647-22949` 的 `gObjTargetGuildWarCheck/gObjGuildWarEndSend/gObjGuildWarEnd/gObjGuildWarProc/gObjGuildWarCheck/gObjGuildWarMasterClose/gObjGuildWarItemGive` —— **函数名与 S21 Lua 绑定逐字相同**，是七季里唯一能"按名字对位"的一季；`protocol.cpp:21766-22029` 11 个 `CGReq*GuildMatching*` + `EDSProtocol.cpp:3582-4127` 17 个 `GDReq/DGAns*GuildMatching*` 是 0xED 的完整双向；`TUnion.cpp` 覆盖联盟 E1/E2/E5/E6/E9。
- **个人商店**：`S9.5:PersonalStore.cpp`（383 处命中，`.h` 74 处）。S21 的 0x7C 十一子码是 IGCN 同源，`PersonalStore.*` 是最可能"改协议头即用"的一份。
- **仓库**：`protocol.cpp:6267-6375`（开仓三重门 + `m_ReqWarehouseOpen`）+ `:782/:10449` 金钱 + `DSProtocol.cpp:2101 GetWarehouseList`，与 S21 的 `m_ReqWarehouseOpen`/0x24 sFlag=22 语义一一对应。
- **为什么排第二**：形态最旧（全局函数 + `m_PlayerData` 大对象），但**协议同源、命名同源**；S12 与之几乎逐行相同（行号见矩阵），可当交叉校验副本。

### Top3 · S13 —— 个人商店与仓库的"干净类"版本，错误码可直接当验收清单

- **个人商店**：`S13:CustomStore.cpp:387/439/467`（`OnPShopOpen`/`OnPShopItemList`/`OnPShopBuyItemRecv`），购买分支把结果码 **0..8** 全部枚举（`:487-622`），S21 的 11 子码验收可直接照这张码表写用例。
- **仓库**：`S13:Warehouse.cpp:138`（`CWarehouse::CGWarehouseClose`）+ `NpcTalk.cpp:1297`，是七季里少见的"仓库独立类"。
- **黑名单**：`S13:CBlockChatUserSystem.cpp:53/74`（`GD_ReqLoadBlockChattingUser` / `DG_ResLoadBlockChattingUser`）是**唯一在 GS 侧完整实现 20 槽黑名单 + DS 读写**的一季，正对 S21 的 `+4056` 20×13B。
- **为什么排第三**：类化最干净、最适合直接翻译成 C#，但公会/聊天弱于 S16，交易状态机弱于 S16。

### 分族一句话

| 族 | 首选 | 文件 | 一句话理由 |
|---|---|---|---|
| 交易 | **S16** | `PlayerTrade.cpp:55` `TradeBegin` | 唯一有 `BeginTransaction/RollBackTransaction` 双人事务，直接补 S21 的回滚断点 |
| 组队 | **S16** | `PartyMgr.cpp` + `PartyMatching.cpp:11-296` | 全局队表 + 0xEF 七子码齐全；踢人参考 `OM:PartyKickHandlerPlugIn.cs` |
| 公会 | **S9.5** | `user.cpp:22647-22949` + `EDSProtocol.cpp:3582-4127` | 函数名与 S21 Lua 绑定逐字相同，匹配族双向 17 函数 |
| 个人商店 | **S9.5** | `PersonalStore.cpp`（383 命中） | 与 S21 0x7C 同源；错误码验收抄 `S13:CustomStore.cpp:487-622` |
| 聊天 | **S16** + **S12** + **CHAT** | `PlayerChat.cpp:346`／`Notice.cpp:122`／`ChatManager.cs:40` | 频道/whisper 用 S16，公告 0x0D 只有 S12 有独立 `CNotice`，聊天房用 IGCN-ChatServer |
| 仓库 | **S13** | `Warehouse.cpp:138` | 独立类、开/关/金钱/密码齐全；语义对位看 S9.5 `protocol.cpp:6267` |
| 跨服 | **S16** | `AuthServer.cpp:242/305/370/445` | 三段鉴权（Request/Result/Auth/AuthResult）最接近 S21 的 JS 48B + JG 回程 |

## 四、仍待证

1. **C1 · S9.5/S12 第 4/5 码**：只核到 `CGTradeRequestSend/CGTradeOkButtonRecv/CGTradeCancelButtonRecv` 三码 + `user.cpp:21657/21748` 掉线取消；"加物品/确认"两码未逐码核。下一步：`rg "CGTradeItem|CGTradeConfirm|CGTradeMoney" S9.5/user.cpp`。
2. **C2 · 组队经验分配（七季全未核）**：本轮没有任何一季取到 `PartyGeneralExperience/PartySpecialExperience` 双表或 `PartyBonusExperienceRate` 的运行时消费点。下一步：S9.5/S12 `PartyClass.cpp`、S16 `PartyMgr.cpp` 搜 `Experience|Exp`。
3. **C2 · 0x43 踢人**：S9.5/S12/S13 未定位独立踢人码（可能夹在 member-delete）；本轮只有 **OpenMU `PartyKickHandlerPlugIn.cs`** 是明确独立的。下一步：`rg "DelMember|KickMember|PartyDel"`。
4. **C3 · S9.5/S12 邮件与黑名单**：`Mail|BlockChat|MailBox` 在 GS 侧 0 hit，但两季都有 EDS 通道 ⇒ 可能走 EXDS 而非 GS。下一步：查 `EDSProtocol.cpp` 的 `MAIL|BLOCK` 段与 DS 0xE9。
5. **C5 · S16 个人商店**：只找到 `npc_talk_personal_shop_board` NPC + `PersonalShop` 日志 appender，**未见 0x7C 容器/买卖**；不排除藏在 `Player.cpp` 的大 switch。下一步：`rg "0x7C|124|ShopItemList" S16/Player.cpp`。
6. **C7 · OpenMU 仓库**：只找到 `OpenWarehouse` 聊天命令与 `MerchantNpc` 的 MerchantStorage，未定位等价 0x81/82/83 的打开/存取 handler；可能是 `TalkNpcHandlerPlugIn` → Storage。下一步：`rg "StorageType|NpcWindow.Warehouse" OM:GameServer`。
7. **C8 · OpenMU**：仅 `PacketType.cs:153/399` 两枚举（注释 `//dont need yet--`），**是否有别路径（如 ConnectServer 切服）未证**；本轮按"只有结构/注释"记 `◐`。
8. **主侧 8 行仍为 0 条端到端可用**：本册只做七季取证，未复核 D 册主侧行号是否随 10-24 后提交漂移；接线前需按 D 册 §4.3 的七条断点顺序复跑一次。
