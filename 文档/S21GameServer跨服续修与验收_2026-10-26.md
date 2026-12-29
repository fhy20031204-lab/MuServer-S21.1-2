# GS跨服续修：协议与配置附件

2026-10-30整理，文件名保留。已完成摘要/历史验收统一见 [联动修复归档](S21跨服联动修复与验收_2026-10-26.md)，当前问题只看 [联动台账](跨服联动缺陷台账_2026-10-26.md)。旧文“商城18/07未接”“商店查询/交易全未闭”的当时状态不作为当前排期；完整原文已归档。

## 一、地图与存档配置契约

配置写入实际加载的 Common.dat `[GameServerInfo]`，而非只改GameServer.ini：

```ini
MoveTargetServers = 21=10.0.0.21:55901
MapServerRoutes = 1=21;2=21
CharacterRequestTimeoutMs = 30000
PendingSaveMemoryLimit = 1024
PendingSaveTtlMs = 300000
PendingSaveDirectory = runtime/character-saves
```

地址/地图只是语法示例，不是部署现场。地图归属重复、远端IPv4/端口无效应在启动检查中拒绝；未列地图保留本服。路线：`RouteMapServer → BeginMapServerMove`，保留源位置，目标选角装载票据目的地。

存档队列按ServerCode分目录；重启/TTL后旧镜像隔离为expired，不能无归属证明盲重放。0x30无数据库提交ACK，仍需跨GS租约/版本仲裁；冻结角色与socket发送不等于提交确认。静态16B票据与名单/动态地址源仍待真实环境核验。

## 二、跨侧身份与派发

- 私聊走DS70目录、72查找、73投递，GS内码02；发送身份来自当前会话，回包按账号/角色/会话号/SessionToken匹配。不要新增GS直连ChatServer来替代原生方向。
- JS05是32B查询/56B回复，更新AccountLevel/Expire并检查opaque echo；JS10/11是无回复命令，不因没有消费者判缺。修改等级的生产命令另验。
- CG7C与EXDS7C的sub空间不同；不能把客户端账号/物品/回调上下文换头直通。货架按完整角色名和20个稀疏800B槽缓存，10只释放指定槽。
- PersonalShopBotSellerNames为重写配置供源：将指定卖家标为U6/20路由，不代表原生MuHelper机器人开店系统已实现。钱包权威结算与GS日志分类为配套实现选择，需保留native A/B差异边界。

## EXDS 配套实现与历史原生字节依据

既有货架修复要求发送方和接收方一致，已配套修正 EXDS 商店广播头、开店缓存状态及成功回码：

- `BuildShopBroadcast`：owner@6（完整 10 字节名字）、title@17（45B）、status@62、pay type@63、count@64；不再把状态写进名字，也不把 Account 当作店名。
- `RebuildShopNodeAsync`：原版 `sub_140017F30` 的 `v115[0]=1` 表示开店；title 来自参数 a4，pay type 来自 a6；成功回码为 32。`request.Branch` 是操作分支，不是币种。
- `0x10` 是清一个槽，不是删除整个商店。

**对 `HIBYTE(_OWORD)` 不凭文字宏名推偏移**。历史取证直接读取 `dump/EXDataServerU.exe` 的机器码（本次文档整理保留该证据，未重新分析二进制）：SHA256 `f2bc0011ce87ff738901f683e6bd748b8b0f6b00363d12f574e6ed7ef7054f1c`。

```asm
14001E108  mov byte ptr [rbp+270h], 0C2h    ; 帧基址 = rbp+270h
14001E173  lea rdx, [rsi+68h]              ; 节点 +104 的 ShopName 字符串
14001E185  lea rcx, [rbp+281h]             ; 目的偏移 = 17
14001E18C  call 140025C54                  ; memcpy
14001E191  movzx eax, byte ptr [rsi+40h]   ; 节点 Status
14001E195  mov byte ptr [rbp+2AEh], al     ; 目的偏移 = 62
14001E19B  movzx eax, byte ptr [rsi+3F1Ch] ; 节点 PayType
14001E1A2  mov byte ptr [rbp+2AFh], al     ; 目的偏移 = 63，非 49
```

GS 原版 `sub_14027B780` 读 `raw+17/+62/+63`，与以上机器码相符。`build/gs-followup-evidence/` 留有提取的原函数和反汇编；本页正文保存关键依据，避免仅依赖未跟踪的 build 目录。

历史收尾联动检查还补齐 EXDS `0xA4/11` 空快照的成员模板：每个 36B 成员块的 `State/LocalIndex+1`（块内 +20/+24）为 -1，其他字节为 0。生产 builder 与测试 builder 共用初始化，避免“测试声称原版哨兵、生产实际填零”。组队协议其余并行修改不计为本轮 GS 成果。


## 三、角色共享布局与清理

GS消费者 `sub_140405210`：Ruud@7424、Reset/Master/Enhance@7428/7432/7436、DngPvP@7452、InventoryCoint@7456长1673、LastGate@9132、坐骑@9136/9137。DS保存消费八属性为整数数值转float，不能按IEEE位重解释。共享定义 `Common/Protocol/src/CharacterWireLayout.cs`。

请求pending超时后关闭并不重试不确定写请求；短回帧保留原pending。公会成员ServerCode已保留，但DS35帧只带一个有效byte，GS不能恢复已截掉高位。源代码入口和复跑方式在当前联动台账/台架说明维护，本附件不复制历史断言计数。
