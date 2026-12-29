# S21跨侧回归：入口与证据边界

2026-10-30按当前工程配置整理。当前问题见 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md)，历史实施见 [联动修复归档](../../文档/S21跨服联动修复与验收_2026-10-26.md)。使用 `S21-*Server/src` 主线；旧 `S21/ServerSource/MU.Server.sln` 是另一份目录快照。

## 构建和指定场景

仓库根目录，先全部构建，再顺序运行测试，避免运行中复制依赖/数据：

```powershell
dotnet build Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj -c Release --artifacts-path build/xsv-check/artifacts
dotnet build S21-ConnectServer/tests/MuServer.ConnectServer.Tests.csproj -c Release --artifacts-path build/xsv-check/artifacts
$xsvBin = (Resolve-Path build/xsv-check/artifacts/bin).Path
$xsvDll = "$xsvBin/MuServer.CrossServer.Tests/release/MuServer.CrossServer.Tests.dll"
dotnet $xsvDll --gs-followup build/xsv-check/gs-followup
dotnet $xsvDll --cs35 build/xsv-check/cs35
dotnet "$xsvBin/MuServer.ConnectServer.Tests/release_win-x64/MuServer.ConnectServer.Tests.dll" --self-test
```

RID项目的artifact目录以实际构建输出为准（通常release_win-x64）；传统CS测试目录为 `S21-ConnectServer/tests/bin/Release/net8.0/win-x64/`。CS生产DLL遇测试参数退出2，不能再沿用旧run.ps1里的CS项；该聚合脚本保留为历史工装，尚需迁移测试路径，不代表本次全部验证入口已修。

`--gs-followup`：EXDS真实builder→GS货架/安全投影、JS真实builder→GS账号等级匹配、两GS宿主经DS私聊/目录和路由。`--cs35`：CS/JS真实宿主、客户端HWID首报与注册GS广播；GS消费者在台架中，非厂商客户端全链。

## 独立进程和数据库场景

不带专项参数、仅传证据目录时运行整套CrossServer场景（会创建隔离SQLite）：

```powershell
dotnet $xsvDll build/xsv-check/full
```

需要64位SQLite3 ODBC Driver；认证由bootstrap显式设置。独立GS/DS通过生产TCP与ODBC handler验证派生八属性整数→SQL REAL、Ruud、1673B InventoryCoint、LastGate往返。此处不是SQL Server过程/触发器/完整schema验收，WZ_*等未支持查询不伪装成功；临时路径及子进程日志保留，程序只终止自己启动的进程。

## 复跑条件（2026-10-31 三处台架订正后）

- **55557 被占时**：开发机若在跑原生 `JoinServer.exe`（其第二监听占 `0.0.0.0:55557`），`CheckConnectServer34` 的 JS 曾因 `JoinServerOptions.ConnectServerPort` 默认 55557 而 bind 10048 整场景崩。现该场景显式 `ConnectServerPort = 0`（OS 分配临时端口，与原版 `bind(…,0)` 同义；场景不寻址第二监听）。判定只认退出码与 `result.json` 的 `passed`，管道接 `tail`/`head` 会吃掉退出码。
- **超时预算**：`CheckRequestDiscipline` cts 已从 12s 放宽到 90s —— GS 启动要串行加载 81 个 Lua 计算模块（本机实测 ~12s，与同机真实服务叠加更紧）。场景断言是 `CharacterRequestTimeoutMs=200` 的请求纪律，与启动速度无关；GS 启动再变慢时先查该 cts，不要先怀疑断言。
- **DS `VerifyFrame` 守卫**：`SendFrameAsDevsAsync` 会把覆写前 `frame[6]/[8]` 上的「调用方自钉对」与实参对撞（0 视为没钉）。手搓测试帧若满填非 0 字节，必须像 `CheckSendOwnership` 那样满填后自钉 `[6]=sub`、`[8]=head` 再取 before，否则守卫抛「钉头被实参覆盖」。这是守卫在拦真错（2026-10-30 查出两条），不要为绿而放宽守卫。

EXDS专项`--exds35`与本体台架的范围及本次结果见 [EXDS主账](../../S21-EXDataServer/docs/EXDataServer_现状总账_2026-10-25.md)及其修复归档；测试仓储通过不证明SqlClient资金/日志事务安全。

其它专项以 `Program.cs` 为准，包括 `--gs-chat-repair`、`--exds35`；参数选择不同，不合并为同一通过率。运行中的GS源输出被锁时用隔离artifact构建，不停止用户服务来覆盖DLL。

## GS本体与隔离数据

GS自检/集成/金标见 [现状入口](../../S21-GameServer/docs/GameServer_现状总账_2026-09-15.md)。生产Common.dat复制在程序根；EventSwitchList台架另查Data下路径。隔离目录若找不到后者，可复制仓内 `S21-GameServer/Data/GameServerInfo - Common.dat` 到隔离GS `Data/`（同源字节），必须记录该夹具准备，不将缺路径说成生产逻辑缺陷。

GS `--personal-shop-test` 在全新输出下会于夹具清旧日志时直接枚举 `ShopPurchaseRecovery`；运行前需在隔离GS程序根创建该空目录。此为夹具准备债，首跑缺目录与补齐后的结果分别记录，不能据此改生产恢复逻辑。

存档重启/TTL隔离不能替代跨GS租约与DB提交ACK；台架按业务身份过滤异步帧，不能假设下一帧必属当前请求。构建、自检、原生静态、既有原版A/B、真SQL和真实客户端结果分别报告。
