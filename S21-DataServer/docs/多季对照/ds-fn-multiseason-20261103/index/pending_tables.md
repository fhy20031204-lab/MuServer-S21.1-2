### 3.5·B 证据不足（机器导出 8 条）
| 批次 | 条目 | 缺什么（note 原文） |
|---|---|---|
| DSM09 | `DataServerHost.cs` `BroadcastDevsFrameToGroupAsync@207` | 按 MapSvrGroup 多播（0x80/1C）：过滤职责四季与原版皆有且我方已实现；唯 group 落位字段静态不可辨，需真机多 GS 帧确认，单 GS 部署一致。 |
| DSM12 | `CBlockChatHandler.cs` `DeleteAsync@152` | 参数化双谓词删除、无回帧、异常吞掉。与读支同列故不太可能错位；定案仍需 IDA 分发器体或真机帧。 |
| DSM12 | `CBlockChatHandler.cs` `InsertAsync@130` | 参数化 INSERT 四列、失败仅记日志、无回帧。我方无拼串注入面；列序自洽。缺证据：分发器 case 0xE9 的 IDA 伪码原文。 |
| DSM12 | `CBlockChatHandler.cs` `ParseDeleteRequest@53` | 解析器拆 0xE9/02 的两谓词。缺证据：FUN_1400296e0 case 0xE9 内联体（IDA 侧）或未反编译函数；真机帧亦可定案。 |
| DSM12 | `CBlockChatHandler.cs` `ParseInsertRequest@47` | 解析器把 0xE9/01 帧拆成四字段。取 18B BlockName 而回帧行内只 11B（见 defects）。缺证据：分发器 case 0xE9 的 IDA 伪码（ida_pseudo/ds_pseudo）或真机 0xE9/01 帧。 |
| DSM16 | `CArcaBattleF8Handlers.cs` `TargetGroup@471` | 按 req[12..13] 取目标组号并夹带短帧回 0；功能定位清楚，但原版分组过滤段的偏移未一手核到。 |
| DSM16 | `CLoginChainHandlers.cs` `HuntingRecordUserOpenLoadAsync@955` | 读 UserOpen 标志并回 20B 单字节帧；S13 同过程名对手已核，原版内联支本轮未读到，待补分发器段。 |
| DSM19 | `CharacterCore.cs` `IsAsciiAlnumName@46` | 开关关时的角色名字符白名单（只放 ASCII 字母数字）。职责方向可信，但原版侧引用点本轮未定位，暂不定案。 |

### 3.5 批次待办（机器导出 6 条，overall 非证据不足）
| 批次 | 条目 | overall | 待办 |
|---|---|---|---|
| DSM02 | `CGuildE0Handler.cs` `ClearRelationAsync@1405` | 有差 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1436 result==1 后按 type 补发 E7（退盟对首领、停战对双方）并接 0xE8 关系通知广播。 |
| DSM02 | `CGuildE0Handler.cs` `LeaveUnionAsync@1451` | 有差 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1489 result==1 时补发首领的 E7 关系名单及 0xE8 通知（与 GS 消费腿同批）。 |
| DSM02 | `CGuildE0Handler.cs` `RelationWriteAsync@1363` | 有差 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1394 result==1 时复用 BuildGuildRelationSnapshotFrame 补发 union/rival 的 E7 名单；0xE8 416B 关系通知需与 GS 消费腿同批接入（GameServerHost.GuildDataServer.cs:21 白名单当前不含 0xE8）。 |
| DSM04 | `DataServerOptions.cs` `BattlePassPath@141` | 有差 | S21-DataServer/src/DataServerOptions.cs:141 同 :120 处置：缺键回退对齐原版（假值默认⇒装载失败）或模板声明该键必配 |
| DSM04 | `DataServerOptions.cs` `MonsterSoulConverterPath@120` | 有差 | S21-DataServer/src/DataServerOptions.cs:120 将缺键回退改为原版等价的假值默认（装载失败⇒禁用），或在模板声明该键必配并注明回退分叉 |
| DSM06 | `GuildFrames.cs` `BuildUnionInfoFrame@547` | 有差 | S21-DataServer/src/Handlers/GuildFrames.cs:566 把 CopyMark(rows[i].Mark, f, o + 1, 25) 改为 32 并删除 :567 的 row[26..32] 清零说明；同时核对 :1122-1127 传入的 r.Mark 为完整 32B，并订正方法注释里『row[26..32] 未取证』的结论 |
