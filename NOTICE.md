# NOTICE · 第三方与原版材料归属

本文件说明本仓库内**不属于本项目创作**的材料、其权属，以及使用边界。
与 [LICENSE](LICENSE) 配套阅读。

---

## 一、MUDevs / Webzen

MU Online 的服务端、客户端美术资源与官方文档由 **MUDevs** 开发、**Webzen** 发行。
本仓库是一个**非官方的逆向研究与 C# 重写项目**，与 MUDevs / Webzen 无隶属、背书或合作关系。

本仓库**包含**下列 MUDevs 原版材料的**脱壳镜像**：

| 文件 | 字节 | MiB | PE 版本资源 | SHA256 |
|---|---:|---:|---|---|
| `artifacts/unpacked-s21/ChatServerU.exe` | 10,463,744 | 9.98 | — | `75febfc5ec2322fc99f7a069bac027a4a5fc32a80371b1b4ba7f1ec9769059e8` |
| `artifacts/unpacked-s21/ConnectServerU.exe` | 19,098,112 | 18.21 | 18.2.2.0 | `dfeed51af6ae0d2b0ebc26b64985678e8399834e0d08edd01020b2b86d064bcc` |
| `artifacts/unpacked-s21/DataServerU.exe` | 14,574,080 | 13.90 | 18.2.2.0 | `a36a92cb3226049f92962a45190dd5c5c7d4cd57923bb4dfd774b89ad9e4635e` |
| `artifacts/unpacked-s21/EXDataServerU.exe` | 46,528,000 | 44.37 | — | `f2bc0011ce87ff738901f683e6bd748b8b0f6b00363d12f574e6ed7ef7054f1c` |
| `artifacts/unpacked-s21/GameServerU.exe` | 94,596,096 | 90.21 | 21.1.2.0 | `279b168f0b451ec48a85f789b548d3a9d6179e2f75d0cb6ceeef39bf2a176880` |
| `artifacts/unpacked-s21/JoinServerU.exe` | 18,419,200 | 17.57 | 18.2.2.0 | `c45f720670e13903e5fec7e9765e7bfb5be4506a0db375375762276149779c4c` |

合计 **203,679,232 字节（194.25 MiB）**。校验清单另见 [`artifacts/unpacked-s21/SHA256SUMS.txt`](artifacts/unpacked-s21/SHA256SUMS.txt)，CI 每次推送都会复验。

> **关于 PE 版本资源**：`ConnectServerU` / `DataServerU` / `JoinServerU` 的版本资源仍是 `18.2.2.0`。
> 这是 MUDevs 沿用旧工程模板所致，**不是季号**；判定 S21 的依据是取证链（内存转储出处、
> 与 `ida_db/s21/` 下 IDA 库的对应关系、GameServer 的 `21.1.2.0` 版本资源），不是这几个字符串。

本仓库**不包含**下列 MUDevs 材料（需自行准备）：

- 原厂发行包数据表（装备 / 地形 / 怪物 / 活动袋等，`S21-GameServer/Data/`）
- 官方 Lua API 文档全文
- 客户端美术资源（MUPAK 等）

### 使用边界

- 这六个文件**是原版商业服务端的可执行映像**，版权归 MUDevs 所有。本项目**不主张**对其所有权。
- 随仓分发的目的**仅限于**：静态分析（IDA / Ghidra / radare2 等）、行为对拍（A/B 逐字节比对）、教学演示。
- **不得**用于商业发行、外挂/私服运营、绕过授权校验或任何侵犯权利人合法权益的用途。
- 它们是**商业服务端程序**，直接运行会尝试连接生产数据库、读取授权许可并可能产生副作用 —— 本仓库把它们当作**静态分析输入**看待，不作为可运行组件。

---

## 二、Themida / Oreans

原版发行包使用 **Themida** 虚拟化加壳保护。本仓库的脱壳件是通过内存转储与导入表修复得到的**研究中间产物**，涉及对保护壳的逆向。

---

## 三、本项目自有材料

以下由本项目原创，采用与仓库相同的许可：

- `S21-*/src/`、`Common/` 下的 C# 实现（清室重写）
- `mu_crypto/`（C99 加密算法清室实现）
- `ghidra_scripts/`、各服 `tools/`、`Test Bot/`（工具链）
- `docs/`、`文档/`、各服 `docs/` 中的分析文档

---

**最后更新**：2026-12-29
