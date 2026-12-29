
## 逐函数判定明细（有差 / 证据不足）

| 主侧函数 | overall | 严重度 | 各侧 | 结论 | 待办 |
|---|---|---|---|---|---|
| DataServerHost::BroadcastDevsFrameToGroupAsync@207 | 证据不足 |  | s95=一致 s12=一致 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 按 MapSvrGroup 多播（0x80/1C）：过滤职责四季与原版皆有且我方已实现；唯 group 落位字段静态不可辨，需真机多 GS  |  |
| DataServerOptions::BattlePassPath@141 | 有差 | 低 | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=一致 | BattlePass 排期文件路径装载还原与原版同构；仅缺键回退语义分叉（同 MonsterSoulConverterPath 类），真实部 | S21-DataServer/src/DataServerOptions.cs:141 同 :120 处置：缺键回退对齐原版（假值默认⇒装载 |
| DataServerOptions::MonsterSoulConverterPath@120 | 有差 | 低 | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=一致 | 周任务文件路径装载还原与原版同构（装载失败皆任务位 -1）；仅缺键回退语义分叉，真实部署 ini 均带键故实部署等价。 | S21-DataServer/src/DataServerOptions.cs:120 将缺键回退改为原版等价的假值默认（装载失败⇒禁用）， |
| CArcaWinGuildInsertHandler::TargetGroup@471 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 按 req[12..13] 取目标组号并夹带短帧回 0；功能定位清楚，但原版分组过滤段的偏移未一手核到。 |  |
| CBlockChatHandler::DeleteAsync@152 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 参数化双谓词删除、无回帧、异常吞掉。与读支同列故不太可能错位；定案仍需 IDA 分发器体或真机帧。 |  |
| CBlockChatHandler::InsertAsync@130 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 参数化 INSERT 四列、失败仅记日志、无回帧。我方无拼串注入面；列序自洽。缺证据：分发器 case 0xE9 的 IDA 伪码原文。 |  |
| CBlockChatHandler::ParseDeleteRequest@53 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 解析器拆 0xE9/02 的两谓词。缺证据：FUN_1400296e0 case 0xE9 内联体（IDA 侧）或未反编译函数；真机帧亦可定 |  |
| CBlockChatHandler::ParseInsertRequest@47 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 解析器把 0xE9/01 帧拆成四字段。取 18B BlockName 而回帧行内只 11B（见 defects）。缺证据：分发器 case |  |
| CGuildE0Handler::ClearRelationAsync@1405 | 有差 | 中 | s95=有差 s12=有差 s13=有差 s16=一致 native=有差 | op230 清关系落地：门位/首领自指/两家分支与 SQL 均对，唯独成功后缺 E7 名单与 0xE8 通知广播，联盟成员服侧关系视图不同步 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1436 result==1 后按 type  |
| CGuildE0Handler::LeaveUnionAsync@1451 | 有差 | 中 | s95=有差 s12=有差 s13=有差 s16=旧季无对应 native=有差 | op235 联盟除名落地：分发器级 pkt[6]==1 门、sub=0x01、双门顺序均忠实；缺成功后对首领的 E7 名单与 0xE8 关系 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1489 result==1 时补发首领的 E |
| CGuildE0Handler::RelationWriteAsync@1363 | 有差 | 中 | s95=有差 s12=有差 s13=有差 s16=一致 native=有差 | op229 关系写落地：门/前置/SQL/48B 回帧与广播都对，但成功后缺原版本带的 E7 关系名单与 0xE8 跨服关系通知，其它服的关 | S21-DataServer/src/Handlers/CGuildE0Handler.cs:1394 result==1 时复用 Buil |
| CLoginNotifyHandler::HuntingRecordUserOpenLoadAsync@955 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=一致 s16=旧季无对应 native=证据不足 | 读 UserOpen 标志并回 20B 单字节帧；S13 同过程名对手已核，原版内联支本轮未读到，待补分发器段。 |  |
| CharacterCore::IsAsciiAlnumName@46 | 证据不足 |  | s95=旧季无对应 s12=旧季无对应 s13=旧季无对应 s16=旧季无对应 native=证据不足 | 开关关时的角色名字符白名单（只放 ASCII 字母数字）。职责方向可信，但原版侧引用点本轮未定位，暂不定案。 |  |
| GuildFrames::BuildUnionInfoFrame@547 | 有差 | 中 | s95=有差 s12=有差 s13=有差 s16=旧季无对应 native=有差 | op233 联盟/敌对信息帧（24B 头+42B×N）：头等价，但每行徽章只搬 25B，后 7B 恒 0，原版与四季都发整枚 32B 徽章。 | S21-DataServer/src/Handlers/GuildFrames.cs:566 把 CopyMark(rows[i].Mark |
