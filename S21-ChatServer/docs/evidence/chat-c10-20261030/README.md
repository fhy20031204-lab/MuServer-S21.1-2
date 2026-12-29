# C10 证据(2026-10-30):C9 四条修复的实测

C9-01/02/03/04 修复后的构建、自检、集成与边界复测。原生判定依据仍是 [C9 证据](../chat-c9-20261029/) 里的 `native-fnCondition.c` / `native-config-loader.c`;本目录记录重写版修复后的行为。

## 与 C9 实测的差异(修复目标)

| 用例 | C9(2026-10-29) | C10(2026-10-30,修复后) |
|---|---|---|
| `ControlIPActive=2` / `-1`(gate-tcp) | effectiveGate=true,0x50 授权后 TCP 接入 | effectiveGate=false,acceptedClients=0(与原生 fnCondition 一致) |
| `ini-port70000`(boundaries) | 退出 1,ArgumentOutOfRangeException | 退出 0,state=stopped,按 WORD 截断绑 4464 |
| `--port abc`(cli-port-invalid) | 退出 0,静默用 INI 端口 | 退出 2,stderr 明确报错 |
| 独立目录 `--integration-test` | 退出 1(GapRegression 找不到源码模板) | 退出 0(源树 repo 根回退 + 内置键集夹具) |
| `ControlIPActive=0` / `1` | — | 行为不变(拒全 / 严格门),见 boundaries.json |

## 文件

- `build.log` / `self-test.log` / `integration-default.log`:仓库默认输出目录,Release、0 警告 0 错误,PASSED。
- `self-test-audit.log` / `integration-audit.log`:独立交付目录 `build/chat-audit-20261030/bin`(复制自默认 Release 输出)内的复测,均 PASSED。
- `boundaries.json` / `gate-tcp.json`:`probe-*.ps1` 生成,口径与 C9 相同。

## 复现

仓库根目录执行；下面 `-o` 是复现方式，历史 C10 独立目录产物实际为默认 Release 输出的复制件：

```powershell
dotnet build S21-ChatServer/src/MuServer.ChatServer.csproj -c Release -o build/chat-audit-20261030/bin
& ./build/chat-audit-20261030/bin/ChatServer.Rewrite.exe --self-test
& ./build/chat-audit-20261030/bin/ChatServer.Rewrite.exe --integration-test
pwsh -File S21-ChatServer/docs/evidence/chat-c10-20261030/probe-boundaries.ps1 -BinaryRoot build/chat-audit-20261030/bin
pwsh -File S21-ChatServer/docs/evidence/chat-c10-20261030/probe-gate-tcp.ps1 -BinaryRoot build/chat-audit-20261030/bin
```

注意:本次台架的 shell 未设 `APPDATA`,NuGet 还原会报 "Value cannot be null. (Parameter 'path1')" / NETSDK1060(环境问题,非仓库问题);当时用 `--no-restore` 构建,并把默认 Release 输出复制到 `build/chat-audit-20261030/bin` 作为独立交付目录。正常 shell 中文档里的 `dotnet build -o` 命令不受影响。

未重跑原版 A/B(与 C9 同口径:原生样本与捕获场景未变,修复不触碰已对拍的帧路径)。
