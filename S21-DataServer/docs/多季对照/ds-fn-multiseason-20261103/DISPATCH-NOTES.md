# 派工补充（与 PROMPT-SPEC.md 一起读，适用于所有 DSMxx 批次）

## 已建好的语料，别重新摸索

| 用途 | 位置 |
|---|---|
| S9.5 DS 函数索引（1,450 条，含行号） | `index/s95_functions.json` |
| 五侧结构清点（文件/类/过程/表/码族） | `index/inventory.json` |
| 数据面逐条取证（每个过程/表在四季与原版二进制里有没有） | `index/dataface_evidence.json` |
| 原版 head→helper→登记 SQL | `E:\MU单机\S20S21服务端逆向\reverse-artifacts\analysis_outputs\ds_headmap_full.json` |
| 原版伪码全文（grep `sub_XXX` / `FUN_XXX`） | `reverse-artifacts\analysis_outputs\ds_all_functions.c` |
| 原版 head 的 SQL 计数（`nsq=0` ⇒ 该族零 SQL） | `reverse-artifacts\analysis_outputs\ds_dispatcher_profile.tsv` |

## 每季该看哪个文件（已实测，直接用）

- **S9.5**：`zSources\DataServer\DSprotocol.cpp`（协议主干，6,811 行 / 199 支）、`EDSprotocol.cpp`（公会/好友/匹配等 EXDataServer 角色）、
  `Eprotocol.cpp`（活动芯片/血色堡/幸运币）、`Fprotocol.cpp`（好友与邮件）、`Query.cpp`（取列与 ExecQuery，列访问器在 `:186/219/231/245/346`）、
  `ItemSerial.cpp`、`DatabaseInstaller.cpp`、`DataServer.cpp`（ini 读取）。
- **S12**：与 S9.5 同族同名，行号整体后移（例：`GDReqUBFCopyCharacter` S9.5 `:6217` → S12 `:6311`）。
- **S13**：`source-files\DataServer\DataServer\` 一功能一类（`Quest.cpp`、`Warehouse.cpp`、`CashShop.cpp`、`GuildManager.cpp`、
  `CastleDBSet.cpp`、`GensSystem.cpp`、`LabyrinthDBSet.cpp`、`EventInventory.cpp`、`OfflineMode.cpp`、`QueryManager.cpp`、`CSProtocol.cpp`、`ESProtocol.cpp`）。
- **S16**：`参考-S16-Legend\Server_Link\`（`GuildMatching.cpp`、`GuildMgr.cpp`、`CastleSiege.cpp`、`ArkaWar.cpp`、`Crywolf.cpp`、
  `Character.cpp`、`ServerSocket.cpp` 表驱动分派、`ServerSocketMgr.cpp` 注册表）。
  **SQL 正文不在这些文件里**：去 `参考-S16-Legend\Common\MuDatabase.cpp` 按 `PrepareStatement(QUERY_*,"…")` 取（251 条）。
  表名是 MySQL 方言（`guild_members`、`character_info`…），**按业务动作对应，别按表名字面比**。

## 已经坐实的事实，可直接引用（不必重做，但不能外推）

1. `config.ini` 是多进程共用文件；`[DataServer]` 段 28 个建角/删角门**不由 DS 读**（原版 DS 二进制串级 0 命中）⇒ 别据此判 DS 漏实现。
2. DS 自己读 `.\DataServer.ini [DataServerInfo]`；原版连接串固化在 `ds_all_functions.c:65036`（DSN 切换属我方新增）。
3. `0x28` 公会匹配族在原版 `nsq=0`（`ds_dispatcher_profile.tsv:94-99`）⇒ 纯内存，旧季落库制不构成我方加表理由。
4. 原版写库常用**裸 `DELETE x`（无 FROM）**与 `%s/%d` 拼接；主侧参数化、fail-closed、事务回滚更严 ⇒ 属**已接受差异**，不判有差。
5. 无行/缺列哨兵与未初始化窗口：我方清 0 或按既有样本填 FF，与原版"沿用上一次缓冲"不同 ⇒ 属已接受口径，别升格为缺陷。
6. 出帧整数化按 `atoi`/`atoi64` 向零截断，脏值不丢整帧；四季同语义。

## 判定纪律（易错点）

- 纯载体（record/struct 构造、只回码号与日志名的成员）⇒ 默认 `一致`，不因旧季字段名不同判差。
- 主侧**多做了一层安全网**（原版从不查库、我方加兜底 SQL；原版不校验、我方校验）⇒ `一致` + `diff` 点明，不判有差。
- 真缺陷要能指出**后果**：其它服视图不刷新、币栏被清零、SQL 已写但结果未回、异常吞掉后续腿……写不出后果就降级为 `diff` 说明。
- 四季与原版**同向**而我方缺一条腿 ⇒ `有差`；只有旧季有、原版没有 ⇒ 不是缺口。

## 收口

`overall` 次序：`有差 > 证据不足 > 我们多实现 > 一致 > 旧季无对应`。
某季 `旧季无对应` 而另一季或原版有真对手 ⇒ **不得**压成 `旧季无对应`。
最后一行只输出：`DONE <DSMxx> <函数条数> <有差条数>`
