# MU Online 服务端 · 逆向工程与 C# 重写（S21.1-2）

> **这是一份不完整的 C# 重写。**
> 以 **MUDevs** 商业服务端（S21.1-2，Themida 虚拟化加壳）为**行为基准**，用 .NET 8 重新实现的一套 MU 服务端。
> **功能没有做完** —— 只覆盖部分协议与业务面，缺件以各服「现状总账」为准。
> 与 MUDevs 无隶属关系，**非官方实现**。

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Build](https://img.shields.io/badge/build-10%20projects%20%C2%B7%200%20warn%200%20err-brightgreen)]()
[![License](https://img.shields.io/badge/license-研究用途-blue)](LICENSE)
[![Unpacked](https://img.shields.io/badge/S21-脱壳件-6%2F6%20servers-9c6)](artifacts/unpacked-s21/README.md)

---

## 这是什么

对 **MUDevs S21.1-2** 商业服务端的逆向工程，以及一套**与其行为兼容、但尚未完成**的 .NET 8 重写。

原版是 Themida 虚拟化加壳的商业发行包：没有符号、没有源码。本项目的做法是：

1. **脱壳**（内存转储 + 修复导入表）—— S21 六服全部成功；仅 GameServer 一服即恢复 **19,493 个函数**
2. **静态恢复**（IDA / Ghidra 反编译、字符串驱动命名、虚调用链行走）
3. **行为验证**（A/B 对拍：重写版与原版对同一报文**逐字节**比对）
4. **清室重写**（按已知行为重新实现，**不复制反编译产物，也不复制 MUDevs 源码**）

「基于 MUDevs」的准确含义：**行为目标、协议语义、数据模型对齐 MUDevs 发行版**；实现是独立写出的 C#，不是 MUDevs 源码的翻译或移植。

当前规模（`git ls-files` 直出）：

| 项 | 数量 |
|---|---|
| C# 源码 | **767 个 `.cs` / 254,311 行** |
| 分析文档 | **276 份 `.md`** |
| 入库文件 | **2,082** |
| S21 脱壳二进制 | **6 个**（六服齐，194 MiB） |
| 功能完成度 | **不完整** —— 逐服覆盖率见下方「现状账」 |

---

## ⚠️ 公开范围

这个仓库是**精选子集**，不是完整工作区。

**含**（有意入库）：

| 内容 | 说明 |
|---|---|
| `artifacts/unpacked-s21/` 六个脱壳二进制 | 静态分析基准，同时是 A/B 对拍里「原版」那一侧。**原版版权归 MUDevs**，分发边界见 [NOTICE.md](NOTICE.md) 与 [LICENSE](LICENSE) |

**不含**：

| 不含 | 原因 |
|---|---|
| `S21-GameServer/Data/`（装备 / 地形 / 怪物 / 活动袋表，862 份） | 原厂发行包数据，版权归 MUDevs |
| 官方 Lua API 文档全文 | 同上，不在此再分发 |
| `ida_db/`（IDA 数据库，约 2.3 GB） | 可由本仓脱壳件重建，属投影不属证据 |
| IDA 会话工作目录 | 工具过程缓存，非项目资产 |
| **S20 一代的全部材料**（源码、脱壳件、逆向作业结论、跨季差分取证） | 本仓**只发布 S21 一代**；跨季对比的结论保留在 S21 各服文档里，其原始取证件不随仓分发 |

**这意味着仓库 clone 下来能编译，但跑起来缺数据表。** 补数据只需一步：

```bash
# 把你自己的 MUDevs 发行包里的 Data/ 放到这里
cp -r "<发行包>/GameServer/DATA" S21-GameServer/Data
```

缺数据时编译照常通过（相关 `<None>` 构建项已按 `Exists()` 条件跳过），运行期装载器会落空表并 `Warn`。

---

## 仓库结构

```
mu-server/
├── S21-ConnectServer/     选服 · TCP 44405 / UDP 55557
├── S21-GameServer/        主战场：世界 / 战斗 / 经济 / 跨服 · 最大子系统
├── S21-DataServer/        落库主链 · 分发表覆盖度最高
├── S21-JoinServer/        账号 · 登录 · 换服
├── S21-ChatServer/        聊天 · 加解密算法已完整恢复
├── S21-EXDataServer/      好友 / 邮件 / 组队 / 个人商店
│
├── Common/
│   ├── Protocol/          共享协议库（C1/C2/C3/C4 分帧、粘包拆包）
│   └── CrossServer.Tests/ 跨服联调用例
│
├── artifacts/unpacked-s21/  S21 六服脱壳二进制（研究材料，见 NOTICE.md）
├── mu_crypto/             加密算法 C99 实现（零依赖）
├── ghidra_scripts/        Ghidra 自动化脚本
├── reverse-artifacts/     逆向产物：分发表、函数清单、伪码
├── Test Bot/              对拍工具箱（bot / 探针 / 缺口台账）
└── 文档/                  全仓文档索引，从这里进
```

---

## 快速开始

### 环境

- .NET 8.0 SDK
- Windows x64（服务端为非托管互操作优化过）
- MS SQL Server 或 LiteSQL（仅 DataServer / EXDataServer 需要）

### 构建

```bash
git clone <this-repo> mu-server
cd mu-server

# 全部 10 个项目
dotnet build MU.Server.sln -c Release
```

预期输出 `0 个警告` `0 个错误`。单独构建某个服务：

```bash
dotnet build S21-GameServer/src/MuServer.GameServer.csproj -c Release
```

### 运行自检

每个服务都带一套自检台架，不需要客户端。其中 DataServer 的完整自检**不需要数据库**：

```bash
dotnet S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll --self-test
dotnet S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll --integration-test
```

最后一行应输出 `CROSS-SERVER TEST PASSED (scripted SQL + loopback TCP; no live database writes)`。

> **GameServer 的 `--self-test` 需要数据表就位。** 它把「部署件必须随二进制就位」当硬前提，
> 缺 `Data/Effect.txt` 等件会直接抛 `InvalidOperationException` —— 这是刻意的（台架全绿不等于能跑）。
> 先按上一节补好 `S21-GameServer/Data/`，再跑：
>
> ```bash
> dotnet S21-GameServer/src/bin/Release/net8.0/GameServer.Rewrite.dll --self-test
> ```

> `S21-ChatServer` / `S21-ConnectServer` 设了 `RuntimeIdentifier=win-x64`，产物在 `bin/Release/net8.0/win-x64/`。

### 配置

真实 `.ini` 从模板复制，**口令一律留空**走环境变量或部署机填写：

```bash
cd S21-DataServer/src
cp DataServer.ini.template DataServer.ini
```

支持的数据库环境变量：`MUDS_DB_PASSWORD` / `MUDS_DB_USER` / `MUDS_DB_SERVER` / `MUDS_DB_DATABASE`（各服前缀不同，见对应模板注释）。

---

## 架构

```
                        客户端 (MU Client)
                              │
                     ConnectServer :44405   ← 选服
                              │
        ┌─────────────────────┼─────────────────────┐
        │                     │                     │
   GameServer :55901    JoinServer :55970    ChatServer :55980
        │                     │                     │
        └──────────────┬──────┴─────────────────────┘
                       │
                 DataServer :55960
                       │
              MS SQL Server / LiteSQL

            EXDataServer :55981  ← 单监听面
            GameServer 与 ChatServer 都拨入它，它自己不向外连
```

---

## 逆向方法

**静态优先。** 动态调试只能验证猜想，不能建立覆盖。整条链是：

1. **脱壳** → 内存转储、修复 OEP 与导入表 —— 产物即 [`artifacts/unpacked-s21/`](artifacts/unpacked-s21/README.md)，带 SHA256 清单
2. **原语普查** → 函数体量、字符串引用、vtable 布局
3. **密钥提取** → 从 `.rdata` 与初始化路径取常量
4. **Ghidra/IDA 反编译** → 批量伪代码，按 RVA 建索引
5. **字符串驱动命名** → 从日志字符串反推函数语义（DataServer 侧由此命名 411 个函数）
6. **虚调用链行走** → 沿构造函数链静态恢复 vtable

**三阶取信**：二进制字符串 ≥ 伪代码 > 脚本 > 文档。
任何结论都要能追到具体 RVA；文档写错就当文档错，不改二进制。

## 验证体系

| 手段 | 做法 |
|---|---|
| **A/B 对拍** | 起一个连真库的重写版实例，与原版对同一报文**逐字节**比对 |
| **断原版演习** | 真实 GameServer + 代理切换 + 长跑，验证重写侧不依赖原版存活 |
| **落库状态验证** | 数据库 A/B + 标记值帧隔离，确认写入语义而非仅报文形状 |
| **金标台架** | 录制真实帧序列作基线，回归时重放比对 |

这三层是分开的：**实装 ≠ 可达**，**台架全绿 ≠ 能跑**。仓库里的文档按这个口径写，不把「编译过」说成「验证过」。

---

## 现状账（做到哪了）

| 服务 | 现状与缺口 | 协议 / 取证 |
|---|---|---|
| GameServer | [缺口总账](S21-GameServer/docs/GS缺口总账_2026-10-25.md) | [协议与取证手册](S21-GameServer/docs/GameServer_协议与取证手册.md) · [代码地图](S21-GameServer/docs/GameServer_代码地图_2026-09-20.md) |
| DataServer | [现状总账](S21-DataServer/docs/DataServer_现状总账_2026-09-14.md) | — |
| EXDataServer | [现状总账](S21-EXDataServer/docs/EXDataServer_现状总账_2026-10-25.md) | [协议与持久化](S21-EXDataServer/docs/EXDataServer_协议与持久化手册.md) |
| JoinServer | [总览](S21-JoinServer/docs/JoinServer_总览_2026-10-27.md) | [协议与取证](S21-JoinServer/docs/JoinServer_协议与取证手册.md) |
| ChatServer | [现状总账](S21-ChatServer/docs/ChatServer_现状总账_2026-09-17.md) | [协议与取证](S21-ChatServer/docs/ChatServer_协议与取证手册.md) |
| ConnectServer | [现状与功能对照](S21-ConnectServer/docs/ConnectServer_现状与功能对照.md) | — |

**全仓入口：[ `文档/README.md`](文档/README.md)** —— 全部文档索引，并标出「哪份说了算」。
另见 [现在做到哪](文档/现在做到哪.md)（全仓唯一现况承载点）与
[六服实施记录与路线图](Common/Docs/六服实施记录与路线图.md)（技术路线与实施流水）。

> 文档中部分锚点指向私有工作区（IDA 取证底稿、逐函数对比表）。这些是**过程证据**，不随本仓库分发，
> 但结论与推导都写在各服总账里。

---

## 加密库

`mu_crypto/` 是原版三套加密算法的清室 C99 实现，零依赖、可独立编译：

```c
void xor32_encrypt(uint8_t *data, size_t len);                              // 32 字节异或表
void simplemodulus_encrypt(uint8_t *data, size_t len);                      // New 变体 8/11 + 计数器
void desx_encrypt(const uint8_t *plaintext, uint8_t *ciphertext);           // DES + 前置白化
```

三个算法的常量均从原版二进制提取，并有逐字节对拍用例。

---

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。欢迎的方向：逆向方法论、协议分析、代码质量、工具链。

提交前请确保 `dotnet build MU.Server.sln -c Release` 仍是 0 警告 0 错误 —— 仓库开了 `TreatWarningsAsErrors`。

## 许可与免责

**仅用于逆向工程研究与学习，不得用于商业或生产环境。**

- 原版服务端及其**脱壳二进制**（`artifacts/unpacked-s21/`）版权归 **MUDevs** 所有；本项目不主张所有权，随仓分发仅供研究比对
- 本仓库的 C# 代码为**清室实现**（clean-room），基于行为观察与协议逆向，**不含反编译源码或 MUDevs 源码的直接复制**
- 原厂数据表与官方 Lua API 文档**不在本仓库**，需自行准备
- 详见 [LICENSE](LICENSE) 与 [NOTICE.md](NOTICE.md)

使用者需自行确保其行为符合所在司法辖区法律。项目作者不对因使用本项目造成的任何直接或间接损害负责。
