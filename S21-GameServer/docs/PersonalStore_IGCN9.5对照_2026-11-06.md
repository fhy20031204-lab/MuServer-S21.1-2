# IGCN 9.5 `PersonalStore` ↔ 本仓个人商店 对照（2026-11-06）

> **用途**：把 IGCN 9.5 的 `CPersonalStore`（29 个函数 / 2,026 行）逐格对到本仓实现，
> 找出「原版有、本仓可能没有」的判据门。
>
> **来源**：`E:\IGCN S21\IGCN-S9.5-完整版\zSources\GameServer\PersonalStore.cpp`
> **本仓库位**：`S21-GameServer/src/GameServerHost.Shop.cs` · `PersonalShopProtocol.cs` ·
> `PersonalShopShelfCache.cs` · `GameServerHost.ShopPurchase.cs` · `ShopWithdraw.cs` · `ShopRecovery.cs`
>
> ⚠ **本册不是判据源**。9.5 的 result 码、地图常量、Lang 下标**都不是 S21 的**，
> 一律回 `GS缺口总账 §二` 的 `GS-EX-09~13` 与本仓 `手册 §11.x` 取证后再落码。

---

## 〇、先说架构差异（决定了搬运方式）

| | IGCN 9.5 | 本仓 |
|---|---|---|
| 逻辑位置 | `CPersonalStore` **全在 GameServer 进程内** | GS 只做转发，逻辑落 **EXDataServer** |
| 存档 | `GD*` 系列直接调 `DSProtocol`（MSSQL 存储过程） | `ExDataServerOuterProtocol` 往返 |
| 物品状态 | `gObj[].Inventory1[]` 全局数组 | `GameObject` 对象图 + `PersonalShopShelfCache` |
| 包 | 进程内 `IOCP.DataSend` 直发 | `PersonalShopProtocol` 构帧 + EXDS 回包 |

⇒ **代码结构不能照搬**（29 个函数里 6 个是 `GD*`，在本仓等于"EXDS 侧职责"）。
**能搬的是判据门与门序**——那些和架构无关。

---

## 一、标记价格 `CGPShopReqSetItemPrice`（L31–139，109 行）

判据链**严格按此顺序**，命中即返回：

| # | 判据 | 动作 | result |
|---:|---|---|---:|
| 1 | `gDoPShopOpen == FALSE` | 回 | **0** |
| 2 | `!gObjIsConnected(aIndex)` | **静默 return（不回复）** | — |
| 3 | `Type != OBJ_USER` | **静默 return** | — |
| 4 | `Level <= 5` | 回 | **5** |
| 5 | `!INVENTORY_RANGE(btItemPos)` | 回 | **2** |
| 6 | `!IsItem()` | 回 | **3** |
| 7 | `gObjCheckSerial0ItemList()` | **`GCReFillSend(Life,0xFD,1,Shield)` + 日志，不回复** | — |
| 8 | `!gObjInventorySearchSerialNumber()` | **同上，反复制命中** | — |
| 9 | 四个价格全 `<= 0` | 回 | **4** |
| 10 | `Penalty & 4` 或 `Penalty & 8` | 回 | **6** |
| 11 | — | 写 `m_iPShopValue` / `m_wPShopBlessValue` / `m_wPShopSoulValue` / `m_wPShopChaosValue`；`ItemAttribute[].Name[31]=0` | **1** |

**result 码表（标记价格）**：`0`=功能关 · `1`=成功 · `2`=位置越界 · `3`=物品不存在 · `4`=价格≤0 · `5`=等级<6 · `6`=封禁

### ⚠ 三个高价值细节

1. **门 2/3 是静默的** —— 未连接 / 非角色，原版**不回包**。回包反而是缺陷。
2. **门 7/8 是反作弊清血** —— 不是 result 码，是 `0xFD` 的 `GCReFillSend`（生命重置帧 + 日志）。这两条在本仓有没有，需要对着 `GS-EX-09~13` 核。
3. **价格是四路**：金币 + Bless + Soul + Chaos，各 2~4 字节拼（`MAKE_NUMBERDW(MAKE_NUMBERW(...))`）。四路全 0 才拒。

---

## 二、开店 `CGPShopReqOpen`（L152–316，165 行）

| # | 判据 | 动作 | result | 消息 |
|---:|---|---|---:|---|
| 1 | `gDoPShopOpen == FALSE` | **静默 return** | — | — |
| 2 | `!gObjIsConnected` | 静默 return | — | — |
| 3 | `Type != OBJ_USER` | 静默 return | — | — |
| 4 | `!m_bSecurityCheck` | 回 | **3** | 394 |
| 5 | `g_NewPVP.IsDuel()` | 静默 return | — | 313 |
| 6 | `g_NewPVP.IsObserver()` | 静默 return | — | 314 |
| 7 | `Level <= 5` | 回 | **2** | — |
| 8 | `Penalty & 4/8` | 回 | **3** | — |
| 9 | `CC_MAP_RANGE(MapNumber)` | 回 | **0** | 115 |
| 10 | `MapNumber == MAP_INDEX_CHAOSCASTLE_SURVIVAL` | 回 | **0** | 563 |
| 11 | `m_JoinUnityBattle \|\| ServerType==BATTLECORE` | 回 | **0** | 621 |
| 12 | `m_bIsMining` | 回 | **4** | — |
| 13 | `IsEquipPickax()` | 回 | **4** | — |
| 14 | `IsMapBattleZone(MapNumber)` | 回 | **0** | — |
| 15 | `m_IfState.use` 且 `type != 8` | 静默 return | — | — |
| 16 | `!gObjFixInventoryPointer()` | （后续 L272+，未读完） | — | — |

**result 码表（开店，与标记价格**不同**）**：`0`=地图不允许/战场/Gens 区 · `2`=等级<6 · `3`=安全校验失败或封禁 · `4`=采矿中或持镐

### ⚠ 两套 result 码不能混用

同一个 `result=2`：标记价格里是"位置越界"，开店里是"等级<6"。**按消息分派时别复用常量表。**

---

## 三、29 个函数 → 本仓对照位

| # | 9.5 函数 | 行 | 本仓对应 | 状态 |
|---:|---|---:|---|---|
| 1 | `CGPShopReqSetItemPrice` | 109 | `GameServerHost.Shop*.cs` 上架腿 | 待核（判据链见 §一） |
| 2 | `CGPShopAnsSetItemPrice` | 12 | `PersonalShopProtocol.BuildRegisterClientReply` | 待核 result 码 |
| 3 | `CGPShopReqOpen` | 165 | 同上 | 待核（判据链见 §二） |
| 4 | `CGPShopAnsOpen` | 12 | 同上 | 待核 |
| 5 | `CGPShopReqClose` | 32 | `ShopWithdraw` / `ShopRecovery` | 待核 |
| 6 | `CGPShopAnsClose` | 19 | 同上 | 待核 |
| 7 | `CGPShopReqBuyList` | 147 | `PersonalShopShelfCache.BuildShelf` | 待核 |
| 8 | `CGPShopAnsBuyList` | 84 | 同上 | 待核 |
| 9 | **`CGPShopReqBuyItem`** | **705** | `GameServerHost.ShopPurchase.cs` (65 KB) | **最大的一块，未逐行读** |
| 10 | `CGPShopAnsBuyItem` | 14 | 同上 | 待核 |
| 11 | `CGPShopReqCloseDeal` | 12 | 同上 | 待核 |
| 12 | `CGPShopAnsSoldItem` | 13 | 同上 | 待核 |
| 13 | `CGPShopAnsDealerClosedShop` | 11 | 同上 | 待核 |
| 14 | `PShop_ViewportListRegenarate` | 165 | `BuildOwners` | 待核 |
| 15 | `PShop_CheckInventoryEmpty` | 14 | 购买前置 | 待核 |
| 16 | `gObjInventoryItemSet_PShop` | 24 | 槽位操作 | 待核 |
| 17 | `gObjInventoryItemBoxSet_PShop` | 33 | 槽位操作 | 待核 |
| 18 | `CGReqSearchItemInPShop` | 23 | `GCPShop_SearchItem` | 待核 |
| 19 | `CGReqPShopLog` | 33 | 无对应？ | 待核 |
| 20 | `GDRequestPShopItemValue` | 16 | **EXDS 侧** | 架构不同 |
| 21 | `GDUpdatePShopItemValue` | 5 | EXDS 侧 | 同上 |
| 22 | `GDAllSavePShopItemValue` | 34 | EXDS 侧 | 同上 |
| 23 | `GDDelPShopItemValue` | 12 | EXDS 侧 | 同上 |
| 24 | `GDMovePShopItem` | 14 | EXDS 侧 | 同上 |
| 25 | `GDAnsPShopItemValue` | 34 | EXDS 侧 | 同上 |
| 26 | `GCPShopItemValueInfo` | 51 | 待核 | 待核 |
| 27 | `GCPShop_AllInfo` | 86 | `BuildShelf` | 待核 |
| 28 | `GCPShop_SearchItem` | 89 | 搜索腿 | 待核 |
| 29 | `PShop_CheckExistItemInInventory` | 28 | 防复制 | 待核 |

---

## 四、待核清单（按价值排）

### ★ 已核第 1、3 项（2026-11-06 现查 `S21-GameServer/src`）

| 原版门 | 本仓对等物 | 判定 |
|---|---|---|
| `gObjCheckSerial0ItemList` | `Serial0` / `SerialZero` **0 命中** | **无对等物** |
| `gObjInventorySearchSerialNumber`（**全背包**扫描） | `DuplicateItemGuard` 51 处 / 12 文件；`PersonalShopShelfCache.CountSerial` 存在 | **有机制，但范围更窄** |
| 命中后 `GCReFillSend(Life,0xFD,1,Shield)` 清血 | `RefillSend` 0 命中（`0xFD` 在 21 个文件另有用途） | **无对等动作** |

**结论**：本仓的查重是 `DuplicateItemGuard` + `CountSerial`（只扫**卖家已开张摊位**的 20 架 × 5 件），
原版扫的是**整个背包**。⇒ 这两道门填补的正是 **G-42** 的缺口
（`+1248/+1288/+3968` 容器未建模 ⇒ 跨容器同 Serial 再现不能完整检出）。

⚠ 是否要补「全背包扫描」属产品决策：原版是**静默清血**（不是 result 码），
照抄会改变可见行为。按本仓规矩「不擅自比原版更能做」，先登记不落码。

### 其余待核

1. **标记价格的门 7/8** —— `Serial 0` 与 `gObjInventorySearchSerialNumber` 的反作弊清血，本仓有没有？
2. **两套 result 码是否分开** —— 若复用同一张常量表，`result=2` 会歧义。
3. **静默 return 的三处**（未连接 / 非角色 / Duel+Observer）—— 本仓是否误发了回包。
4. **开店的第 12/13 门**（采矿中 / 持镐）—— 采矿是第一刀（R231）刚落的系统，容易漏。
5. **`CGPShopReqBuyItem` 705 行** —— 购买主链，本仓 65 KB 的 `ShopPurchase.cs`，必须逐段落对。

---

## 五、没读的部分（明确边界）

- `CGPShopReqBuyItem`（L611–1315，705 行）：只看了函数签名，**未读体**。
- `CGPShopReqOpen` L272 之后（约 45 行）：`gObjFixInventoryPointer` 之后的收尾。
- `CGPShopReqBuyList` / `PShop_ViewportListRegenarate`：只看了边界，未读体。

⇒ 本册 §一/§二 的判据链是**已读实据**；§三 的状态列除 §一/§二 外的都是**待核**，不是"已确定缺失"。
