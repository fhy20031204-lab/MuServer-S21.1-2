# S21-DataServer

MU S21.1-2 DataServer 重写与逆向工程。

- [现状与剩余缺口](docs/DataServer_现状总账_2026-09-14.md)：多赛季对照、已修简表、未闭项与验收边界，唯一进度入口。
- [架构与协议](docs/DataServer_架构与协议手册.md)：宿主、分派、DEVS布局与数据库连接。
- [逆向环境与工具](docs/DataServer_逆向环境与工具手册.md)：伪码资产、取证与复跑。
- [工具入口](tools/README.md) / [NativeAB](tools/NativeAB/README.md)：路由检查、隔离原版对拍。

在仓库根构建与检查：

```powershell
dotnet build S21-DataServer/src/MuServer.DataServer.csproj -c Release
dotnet S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll --self-test
dotnet S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll --integration-test
```

正常运行须从 `src/DataServer.ini.template` 准备DataServer.ini或显式传 `--config`；缺ini退出2。测试/导出命令走独立入口。自检是脚本SQL/回环检查，不能替代真实客户端与SQL Server验收。

旧对比/修复流水已合并；独有证据保存在[单一历史取证包](docs/evidence/DataServer_历史取证_截至2026-10-29.zip)，不再作为日常待办入口。
