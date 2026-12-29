# DataServer 架构与协议

2026-11-03复核。本页只维护结构与协议规则；进度、数量和未闭项统一见[现状总账](DataServer_现状总账_2026-09-14.md)。

## 生产路径

`Program → DataServerOptions → DataServerHost → ServerConnection → HeadDispatcher → IDataHandler → SQL/内存态/中继 → 发送`。

- `Program`处理命令行、显式配置装载、stop.request和关停；缺配置在监听/建库前退出2（`Program.cs:57-63`）。
- `DataServerHost`装配真实注册表、槽位、调度器与广播委托；运行时注册导出用`--dispatch-inventory`（冲突表拒导出）。
- `HeadDispatcher`精确(head,sub)优先于head通配（`HeadDispatcher.cs:52-55`）；E0由handler按tag7再分派。重复注册记冲突并覆盖，宿主启动时记账，不能靠覆盖实现正常路由。
- 路由可达性判定以`docs/dispatcher_route_overlay.json`为基线（已审核精化：退役聚合head/补键/必精确键/分支映射），由`tools/dispatcher_reconcile.py`消费；路由现值（324键/93 head）见总账§一。规范路由匹配数、运行注册键数和handler类数分别统计，不能互换。
- handler有手工/声明式SQL、参数化同构族、内存状态与定向/组播转发，`FeatureCatalog`只提示不证明完成。
- `ServerLog`分主日志与报文日志（PACKET_LOG）并滚动；`runtime/status.json`、`runtime/stop.request`用于状态与优雅关停。

## DEVS布局

```text
[0] 0x38 | [1..4] u32LE总长 | [5] 0xF9 | [6] sub | [7] tag7 | [8] head | [9] 0 | [10..] body
```

- 通常head取[8]、sub取[6]；E0公会族判别字节取[7]（[6]恒0）。tag7不能统一写成0x02，须按具体操作保留。
- 传统C1/C3的head/sub位于2/3，C2/C4位于3/4；不要将传统帧偏移直接用于DEVS。
- 应答码不保证与请求相同，例如ITL回包head为0x7D；以原版具体路径为准。
- 账号/角色名按GBK固定字节槽处理；会话echo按原请求原样回填，不能按重写后的字段重新拼接。
- 名字校验：禁字符位图`0x8500000000`只含`0x20/0x22/0x27`；`EnableSymbolsOnName=0`（原版缺省）时另限ASCII字母数字；`BadSyntax.txt`子串表由建角、改名、`0x0A`共用。
- 战盟/迷宫广播按槽分组：`0xF8/38·41·43·47·4B`与`0x3E`只发给`req`指定组的GS，不再全量广播；`0x80/0F·17`仍按原版全槽广播。
- 仅比较原版明确赋值的窗口；残留栈区清零是托管实现选择，不宣称全帧逐字节一致。
- 统一经`ServerConnection.SendFrameAsync`/`SendFrameAsDevsAsync`等发送并自校验帧长（`DataServerHost.cs:1419/1460`）；slot、ServerCode和组播组不是同一种目的标识。
- 注册后主动推送由`Handlers/RegistrationPushFrames.cs`构建：注册ACK之后F2/00周任务、F3/00主属性、90/02赛季状态。F2/01是另一条查询应答，不能按周广播格式消费。

## SQL与部署

`Repositories/IDbConnectionFactory.cs`统一组串、脱敏、建连超时与有限重试；handler负责参数与事务，Create/Open不代表驱动层禁用池化。

- 重写版`DbUseDsn=0`走Driver/Server/Database直接连接；显式DSN模式走DSN，覆盖规则见`DataServerOptions.Load`与`DbConnectionString.Build`。原版有两套路径：`SQLConnect`按DSN解释`DataServerODBC`；CQueryManager拼串时按库名解释。NativeAB令临时DSN与临时库同名，同时满足两者。
- 部署从`src/DataServer.ini.template`开始（真ini不入库），真实配置留在部署文件。口令优先取环境变量`MUDS_DB_PASSWORD`（同族`MUDS_DB_USER`/`MUDS_DB_SERVER`/`MUDS_DB_DATABASE`），优先级环境变量>ini>缺省；ini的`DbPassword`恒空，不设变量时建连明确报错（有意fail-loud）。
- `CaptureOnly=1`跳过业务SQL，不能拿其通过证明数据库行为。启动需要随构建部署的`src/Data`载荷。
- `sql/2026-10-27_deathexprecovery.sql`为已确认迁移；原版发行版也没有的死路径对象不批量创建。

逐支SQL/VA与旧版本差异已收进[历史取证包](evidence/DataServer_历史取证_截至2026-10-29.zip)；查现行行为优先读注册表、handler和NativeAB比较窗口。

## 选角与保存帧契约

- 保存帧两个数不合并：`CharacterWireLayout.SaveLength = 9092`为原版声明帧长（GS `sub_14034D990`直接进发送调用），`CharacterSaveLayout.SaveConsumeLowerBound = 9090`为本实现消费下界（末字节`GiantMountStatus@9089`）；拒收门按下界判，9090/9092均放行。原版DS保存路径无长度门：9000..9400仅`sub_1400210D0`的9152一个立即数。
- 选角回帧`[7440]`/`[7444]`是0x28寻队族互斥旗标（公会名命中map A/无公会时角色名命中map B），DS读map本体、公会归属走`GuildMember JOIN Guild`；原版写入的224B`v198`是栈临时量且不再读，回帧无对应窗口。`case 0x24`同理：整段不读`[6]`的原生case须注册head通配，否则`sub≠0`被丢弃。
- 币栏：原版feature45=1时向回帧`[7456..9129)`写1673B`InventoryCoint`；★2026-11-04（D-01 已闭）重写侧选角**按同一门控读该列入帧**（判据=列存在，与保存端 `HasInventoryCoint` 一致），门关时该窗口保持 0；真库两档均已验（总账§3.1 D-01/D-03）。`SelfTest.BatchS`属E7/02复制路径，既不能证明选角不发币栏，也不能证明它发。
- FD/29改从MEMB_INFO取密码是接受的非等价偏差（G-04，裁定见总账§四），不能由"路由已注册"掩盖。
