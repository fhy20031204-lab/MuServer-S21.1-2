# S21 脱壳件（MUDevs S21.1-2）

本目录存放 **S21 六服的原版商业服务端脱壳镜像**，是本仓库逆向工作的**一手输入**，也是 A/B 对拍里「原版」那一侧。

> ⚠ **权属与用途**：这些文件是 MUDevs 商业发行包的可执行映像，**版权归 MUDevs / Webzen 所有**。
> 本项目不主张所有权，随仓分发**仅供研究比对**。详见仓库根目录 [NOTICE.md](../../NOTICE.md) 与 [LICENSE](../../LICENSE)。

---

## 一、里面是什么

| 文件 | 字节 | MiB | PE 版本资源 | 对应 IDA 库 |
|---|---:|---:|---|---|
| `ChatServerU.exe` | 10,463,744 | 9.98 | — | `ida_db/s21/ChatServerU.exe.i64` |
| `ConnectServerU.exe` | 19,098,112 | 18.21 | 18.2.2.0 | `ida_db/s21/ConnectServerU.exe.i64` |
| `DataServerU.exe` | 14,574,080 | 13.90 | 18.2.2.0 | `ida_db/s21/DataServerU.exe.i64` |
| `EXDataServerU.exe` | 46,528,000 | 44.37 | — | `ida_db/s21/EXDataServerU.exe.i64` |
| `GameServerU.exe` | 94,596,096 | 90.21 | 21.1.2.0 | `ida_db/s21/GameServerU.exe.i64` |
| `JoinServerU.exe` | 18,419,200 | 17.57 | 18.2.2.0 | `ida_db/s21/JoinServerU.exe.i64` |

合计 **203,679,232 字节（194.25 MiB）**。校验值见 [`SHA256SUMS.txt`](SHA256SUMS.txt)，CI 每次推送都会复验。

> **关于 PE 版本资源**：`ConnectServerU` / `DataServerU` / `JoinServerU` 的版本资源仍写着 `18.2.2.0`。
> 那是 MUDevs 沿用旧工程模板留下的，不是季号。判定它们属于 S21 的依据是取证链：
> 内存转储出处、与 `ida_db/s21/` 下 IDA 库的对应关系、以及同批 GameServer 的 `21.1.2.0` 版本资源。

---

## 二、怎么来的（脱壳流程）

原版发行包用 **Themida** 做虚拟化加壳保护，没有可直接反编译的映像。脱壳走的是标准研究流程：

1. 在隔离环境中运行目标服务端，让 Themida 完成虚拟化保护后**自行解包**
2. 在 OEP 附近做**内存转储**，拿到解包后的完整映像
3. 用 **Scylla** 重建导入表并修复 PE 头，得到可加载的 `XxxU.exe`
4. 逐个导入表项与运行时内存比对，确认无残留 thunk 空洞
5. 记录 SHA256，登记到本清单

> 同批过程件（原始内存转储、Scylla 中间产物、IDA 数据库）体积合计约 2.3 GB，**不入库**：
> 它们是「投影」不是「证据」，可由本目录的六个文件重新生成。

---

## 三、怎么用

### 作为静态分析输入

```bash
# IDA：直接打开脱壳件（不是加壳的原版 exe）
ida64 GameServerU.exe

# Ghidra：导入后先修 OEP 与导入表
analyzeHeadless GameServerU.exe -import
```

已知规模：仅 `GameServerU.exe` 即恢复 **19,493 个函数**。

### 作为行为对拍基准

对拍台架把「原版」侧换成真实商业服务端，与重写版对同一报文逐字节比对。
台架与用例见 [`Test Bot/`](../../Test%20Bot/)。

### ⚠ 不要直接运行

这些是**商业服务端程序**：启动会尝试连接生产数据库、读取授权许可、并可能产生真实副作用。
本仓库把它们当作**静态分析输入**看待，不是可运行组件。

---

## 四、复现与校验

```powershell
# 校验本目录六个文件是否与清单一致（Windows PowerShell）
Get-Content SHA256SUMS.txt | ForEach-Object {
  $p = $_ -split '\s+', 2
  $h = (Get-FileHash -Algorithm SHA256 $p[1]).Hash.ToLower()
  "{0}  {1}" -f $(if ($h -eq $p[0]) { 'OK  ' } else { 'FAIL' }), $p[1]
}
```

仓库 CI（`.github/workflows/build.yml`）在每次 push / PR 上自动跑同一套校验。

---

**最后更新**：2026-12-29
