# CS `version.dat` / `VersionFile` 取证 —— 兼 `C1 A8` 帧正文来源闭合

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> **最终结论一句话**：`C1 A8`（168 B）不是"版本不匹配公告"，而是**「自动更新参数帧」** ——
> 正文 162 B = ini 的 `HostURL`/`FTPPort`/`FTPLogin`/`FTPPasswd`/`VersionFile` 五个键；
> 服务端**从不打开 `version.dat`**，只把它的**文件名**发给客户端让启动器去 FTP 拉。
> 静态结构 + 运行期取值已双向闭合，168 字节可由 6 个 ini 键确定性算出（§5.1）。
> 五个字段均为**有界拷贝 + 强制 NUL**（100 B 段最多 99 字符、20 B 段最多 19 字符），无越界风险（§2.3 截断实测）。

> 取证对象：`dump/ConnectServerU.exe`（19 MB，脱壳后镜像，**所有反汇编/字节扫描的主基准**）、
> `dump/unpacked_ConnectServer.exe`、`dump/ConnectServer.exe`（原始带壳 56 KB）、
> `dump/s20_unpacked/ConnectServerU.exe`、`dump/s20_unpacked/ConnectServerU_unlicense.exe`
> 语料：`ida_pseudo/ConnectServer_pseudo/shard_000..009.json`（4 643 个函数）
> 工具：pefile 2024.8.26 / capstone 5.0.7 / 自写字节级 `disp32` 扫描（`_cs_*.py`）
> 前置文档：`CS-回帧布局取证.md`（本文在其基础上**订正两处**，见 §0.2）
> 日期：2026-10-23
> **二次修订**：同日 14:00 收到 `cs-runtime` 的运行期实测（`CS-运行期抓帧.md` §3.5），
> 本文 §0 的 #2/#3/#5/#6 与 §5 已被实测**推翻并改写**，见 §0.0「实测覆盖」。
> 静态部分（§1 文件 I/O 台账、§2.1 地址台账、§3 PE 节表证明、§4 CMemScript 方言）**仍然成立**。

---

## 0.0 运行期实测覆盖（以实测为准，本节优先级最高）

`cs-runtime` 用 `.probe_cs/` 里的**原生 `dump/ConnectServer.exe`** 拿到了完整 `C1 A8` 真帧，
并用「改 ini 再抓一次」做了交叉验证。我用 `_probe_cs/_verify_frame.py` 对他们的 hexdump **独立复算 XOR**，逐字节吻合：

```
帧 168 B（hexdump 见 CS-运行期抓帧.md §3.5）
seg0 body[0..99]   -> "host.example.com" + 0x00×84     ← ini HostURL
body[100..101]     -> 49 08 = 2121 (u16LE, 明文)        ← ini FTPPort
seg1 body[102..121]-> "loginuser" + 0x00                ← ini FTPLogin
seg2 body[122..141]-> "passuser" + 0x00                 ← ini FTPPasswd
seg3 body[142..161]-> "other.dat" + 0x00                ← ini VersionFile
与"纯 key 循环"不同的字节数：67 / 162
```

**⇒ 这 162 字节不是「公告文案」，而是「让启动器去 FTP 拉新客户端」的一整套参数**
（`HostURL` / `FTPPort` / `FTPLogin` / `FTPPasswd` / `VersionFile`）——
正是 ini 里 `; Auto Update Settings` 那一组的**全部 5 个键**。

| 我原来的静态结论 | 实测结果 | 处置 |
|---|---|---|
| `0x62B9C8..` 是 BSS 尾巴，**装载后全 0**，无人写 | **被 ini 加载器在运行期填充** | **推翻**。#2 的"零写点"仅在**已静态恢复的 .text 内**成立；写入者在 §0.2-2 已指出的 Themida 虚拟化 init 模块里 |
| 正文 = 纯 `FC CF AB` key 循环 | 只有 95/162 字节是 key 循环，67 字节被真实数据覆盖 | **推翻**，§5 已重写 |
| 帧头 3 字节是 `sscanf` 失败后的未初始化栈值 | ini 有 `Version` 时 `sscanf` 必然成功（`1.02.03`→`01 02 03`；默认 `1.05.91`→`01 05 5B`） | **推翻**，我漏了"ini 缺省值 `1.05.91` 本身就非空"这一点 |
| `dump/` 缺 ini 是"起跑即退出"的原因 | 两个 U 版 dump 在配置齐全下仍 10 ms 退出（`0xC0000026` / `0xFC12A652`）＝**坏 dump**（EP 仍指 `.themida`/`.boot`） | **推翻**（CWD 相对 + 缺省回退的判断本身对，但不是它们退出的原因） |
| `0x14062B9C8` 段"不是 .themida 解密产物" | **仍成立**：它不是壳解密的密文段，而是被 init 模块按 ini 写入的普通可写数据 | 保留（结论同，机制表述已修正） |

**唯一被"实证加强"的一条**：帧的内部结构 `(0,100)(102,20)(122,20)(142,20)` + 段内 key 相位各自从 0 重起
——这正是我 §2.1 从 14 条装载指令推出的 `100 + 2 + 20 + 20 + 20`，与实测**完全一致**。

---

## 0. 结论摘要（6 问逐条，已并入 §0.0 实测修订）

| # | 问题 | 结论（一行） | 证据强度 |
|---|---|---|---|
| 1 | `version.dat` / `VersionFile` 的读取点 | **不存在**。全镜像（19 MB）内 `version.dat`(RVA `0x1C498`)、`VersionFile`(`0x1C4A8`)、`Version`(`0x1C490`) 三个字面量**零代码引用**；唯一的数据文件读取原语 `CMemScript::Load` @`0x14000ED70` 全库只有 1 个调用者，即 `ServerList.dat` 加载器 `0x140016000` ⇒ **已恢复代码里全库仅一处文件读取，且它读的是 ServerList.dat**。`VersionFile` 的值只是**被发进 A8 帧**告诉启动器去 FTP 拉哪个文件，服务端自己**从不打开** `version.dat` | 实证（字节级 xref + IAT 槽 `FF 15` 全覆盖扫描）+ 实测印证 |
| 2 | `0x14062B9C8..0x14062BA76` 的写点 | 在**已静态恢复的 .text（421 个真函数）内零写点**，14 个符号只被 `sub_140004B90` 的 14 条 `movups/mov`（`0x4C35..0x4CC6`）读取；**运行期由 ini 加载器写入**（写入者位于被 Themida 虚拟化的 init 模块，静态不可达） | 静态实证 + 运行期实测 |
| 3 | 该段是否来自 `.themida` 段解密 | **不是壳解密的密文段**。它在 `.data`（VA `0x23000`）里；`VirtualSize=0x71A338`（非页对齐＝真链接器值）`>SizeOfRawData=0x508A00`，RVA `0x62B9C8` 在 raw 末 `0x52BA00` 之后 ⇒ 装载初值为 0，**随后被 init 模块按 ini 覆盖**。`.themida`（`0x7B4000+`）与该 RVA 无交集 | 实证（节表/文件字节）；"运行期被覆盖"已由实测确证 |
| 4 | `version.dat` 的可能格式 | 本 build **不读该文件**，故其内容格式**无关紧要**；真正被使用的是它的**文件名**（ini `VersionFile`，20 字节串）。同族 `CMemScript` 的 `.dat` 方言已由真实 `ServerList.dat` 实证（见 §4.2） | 实证（方言）+ 已证无关（version.dat 本体） |
| 5 | 能否重建出能产生非 `0xFF` 正文的 `version.dat` | **不需要重建 `version.dat`**：正文由 ini 的 5 个键在启动时生成。改 ini 即改正文，**且 162 字节全部可算**（见 §5.1 的字段表与生成算法） | 实证（实测交叉验证） |
| 6 | `Version`/`VersionFile` 与 `0x14000DB00` 的关系 | `0x14000DB00` 只是 `vsscanf` 薄封装。`sub_140004B90` 调的是 `sscanf(g_VersionText /*0x14062B9B8*/, "%u.%u.%u" /*0x14001C748*/, &v25,&v24,&v23)`，**版本三元组 = 解析 ini `Version` 字符串**（缺省 `"1.05.91"` → `01 05 5B`，实测吻合） | 实证（反汇编 + 实测两配置双向验证） |

### 0.1 本轮新增的硬线索

**镜像里带 PDB 路径**（RVA `0x1E830`）：

```
D:\GitHub\MuOnline-MultiVersion\SourceCode\eMU\ConnectServer\x64\Release_EX2102\ConnectServer.pdb
```

⇒ 这版 ConnectServer 的上游是 **eMU / MuOnline-MultiVersion**，编译配置名 `Release_EX2102`。
这解释了 `[MuDevs:%s]`、`EuropeLicenseServer`、`NewLicenseServer`、`www.MuDevs.com` 等整族字符串：
MuDevs 在 eMU 源码上做的二次发行版。
> 二次修订注：**正文语义已不必等源码**——实测已确定它是「Auto Update 五字段」（§2.3）。
> 源码的价值改为：确认那 5 个 `strcpy` 的长度校验、以及 `HostURL` 超长时的截断行为（§8-#4）。

**发行包里的真 ini 把 `Version`/`VersionFile` 留空**（`./.bak_吊炸天ini_20260906/ConnectServer.ini`，实测原文）：

```ini
;==================================================
; Auto Update Settings
;==================================================
Version = 
VersionFile = 
HostURL = 
FTPLogin = 
FTPPasswd = 
FTPPort = 
```

**同款产品的真实部署目录给出的结论完全一致**（`E:/MU单机/S20/MU-S20.2-3/ConnectServer/ConnectServer.ini`，
与逆向样本同属 `MU-S20.2-3`，同目录下就是 18,131,456 B 的 `ConnectServerU.exe`，与 `dump/s20_unpacked/ConnectServerU.exe` 同尺寸）：

```ini
;==================================================
; Auto Update Settings
;==================================================
Version = 
VersionFile = 
HostURL = 
FTPLogin = 
FTPPasswd = 
FTPPort = 
```

且该部署目录 **`ls` 全表无 `version.dat`**（只有 `BANNED_IP/`、`LOG/`、`ServerList.dat` 及其 4 个 `.bak*` 备份）。

⇒ `Version`/`VersionFile` 属于 **「Auto Update Settings」** 组（与 `HostURL`/`FTPLogin`/`FTPPasswd`/`FTPPort` 同族），
在**发行包和真实部署里都是空值**，且**两处都不存在 `version.dat` 文件**（全盘 `find -iname "*version*.dat"` 零命中）。
这是一条**跨两个独立来源**的实证：该功能在这套发行版里从未启用。

### 0.2 对前置文档的两处订正

1. **"全库 4 643 函数无一写它" 的适用边界要收紧**：4 643 个"函数"里 **4 221 个落在 `.themida` 段**（IDA 对壳区误识别的伪函数），真正可读的业务代码只有 `.text` 的 **421 个**（RVA `0x1000..0x1827F`，95 KB）。本文的"全库"结论已改用**字节级全节 disp 扫描**复核，不依赖函数划分，结论不变但依据更硬。
2. **镜像代码不完整**：`GetPrivateProfileStringA`/`GetPrivateProfileIntA` 在 IAT 里存在（`0x140019160`/`0x140019158`），但**全镜像 0 个调用点**；同样 0 调用的还有 `WSAStartup`、以及 `.\ConnectServer.ini`/`BANNED_IP`/`ConnectServerPortTCP` 等**必用**字面量零引用。这不是"死代码"，而是**整个"启动/初始化"子系统不在本镜像的静态代码里**（大概率被 Themida 做了函数级虚拟化，body 已从 `.text` 抽走变为 VM 字节码 —— 与"被保护的是 license/init 模块"的发行策略吻合）。⇒ 严格说法是：**"已静态恢复的 .text 内无 version.dat 读取点"，而非"整个程序无 version.dat 读取点"。**

---

## 1. 问题 1：`version.dat` / `VersionFile` 的读取点

### 1.1 文件 I/O 全台账（`ConnectServerU.exe`，字节级 `FF 15 disp32` 全覆盖）

| CreateFileA 调用点 | 所属函数 | 模式 | 性质 |
|---|---|---|---|
| `0xEA00` | `sub_14000E910` | `GENERIC_WRITE` / `OPEN_ALWAYS` | **日志**：`CreateDirectoryA` + `.\<name>\YYYY-MM-DD.txt` |
| `0xEB6D` | `sub_14000EA60` | `GENERIC_WRITE` / `OPEN_ALWAYS` | **日志行追加**（`WriteFile` @`0xEC6A`） |
| `0xEDB7` | `sub_14000ED70` | **`GENERIC_READ` / `OPEN_EXISTING`** | **唯一读路径**：`CMemScript::Load`（`ReadFile` @`0xEE2D`，`GetFileSize` @`0xEDEE`） |
| `0xF352` | `sub_14000F2B0` | `GENERIC_WRITE` / `CREATE_ALWAYS` | **崩溃 minidump**（`MiniDumpWriteDump`） |

⇒ 4 个 `CreateFileA` 点，**只有 1 个是读**；`ReadFile` 全镜像**仅 1 个调用点**。

### 1.2 `CMemScript::Load` 的唯一调用者

```
sub_14000ECB0  = CMemScript::CMemScript()   （vftable = &CMemScript::`vftable'）
sub_14000ED70  = CMemScript::Load(char* path)
sub_14000EE90  = CMemScript::GetToken()     （主词法器）
sub_14000F250  = GetNumber()                （读 +280 的 float，不推进）
sub_14000F260  = GetNumberNext()            （推进 + 取数）
sub_14000F280  = GetString()                （读 +284，不推进）
sub_14000F290  = GetStringNext()            （推进 + 取串）
```

`0x14000ED70` 的调用者只有 `0x140016000`。而后者的**第一个形参在 IDA 里被直接命名成 `ServerList.dat`**，
并且 `"ServerList.dat"`（RVA `0x1C580`）在 `.text` 里**有且仅有 1 个引用点**：`0x42D4`（同在 `0x140003E20` 附近的主初始化链）。

`0x140016000` 的解析体（节选，实证其语义）：

```c
if ( sub_14000ED70(v21, ServerList.dat) )        // 唯一的文件读取
{
    while ( sub_14000EE90(v21) != 2 )            // 2 = EOF
    {
        if ( !strcmp("end", sub_14000F280(v21)) ) break;   // 字面量 end 收尾
        src[0]  = GetNumber();          // 服务器码
        BYTE1(src[13]) = GetNumberNext();// 标志
        strcpy_s(src+2, 0x20, GetStringNext());  // 服务器名（32 B）
        strcpy_s(..., 0x10, GetStringNext());    // IP（16 B）
        HIWORD(src[12]) = GetNumberNext();       // 端口
        LOBYTE(src[13]) = !strcmp(GetStringNext(), "SHOW");
        ...
    }
    Log(3, "[ServerList] ServerList loaded successfully");
}
```

### 1.3 `version.dat` / `VersionFile` / `Version` 的引用计数

| 字面量 | RVA | `.text` 代码引用 | `.themida` 引用 | 结论 |
|---|---|---|---|---|
| `.\ConnectServer.ini` | `0x1C2B8` | **0** | 0 | 无 |
| `Version` | `0x1C490` | **0** | 0 | 无 |
| `version.dat` | `0x1C498` | **0** | 0 | 无 |
| `VersionFile` | `0x1C4A8` | **0** | 0 | 无 |
| `ServerList.dat` | `0x1C580` | **1**（`0x42D4`） | 0 | 唯一数据文件 |

> 方法说明：对 `.text`/`.rdata`/`.data`/`.themida`/`.boot` 全节做**逐字节** `disp32` 解算（`t = addr + 4 + disp`），
> 再对 IAT 槽做 `FF 15 disp32` 的 `call` 点全覆盖。`.rdata` 内自身字节会被扫出少量伪命中（如 `0x1C579→0x1C580`），
> 已按"源地址是否落在代码节"剔除。

**问题 1 结论**：`version.dat` 在已恢复代码中**没有任何读取点**；已恢复代码里唯一的数据文件读取原语只服务 `ServerList.dat`。
（边界见 §0.2-2：被 Themida 虚拟化的 init 模块不在静态可达范围。）

---

## 2. 问题 2：`0x14062B9C8..0x14062BA76` 的读/写台账

### 2.1 源区精确边界（订正：不是 176 B / 也不是 172 B）

`sub_140004B90` 实际从 `0x14062B9C8` 读到 `0x14062BA75`，**源区跨度 174 B**，其中**被拷贝 162 B**，另有 **3 个 4 B 空洞**：

| 源地址 | 长度 | 符号 | 拷到帧内偏移 | XOR 区 | 读取指令 |
|---|---|---|---|---|---|
| `0x14062B9C8` | 16 | `xmmword_14062B9C8` | 148..163 | **D** | `movups` @`0x4CC6` |
| `0x14062B9D8` | 4 | `dword_14062B9D8` | 164..167 | **D** | `mov` @`0x4C97` |
| `0x14062B9DC` | 4 | —（空洞） | — | — | **零引用** |
| `0x14062B9E0` | 16 | `xmmword_14062B9E0` | 128..143 | **C** | `movups` @`0x4CA8` |
| `0x14062B9F0` | 4 | `dword_14062B9F0` | 144..147 | **C** | `mov` @`0x4C83` |
| `0x14062B9F4` | 4 | —（空洞） | — | — | **零引用** |
| `0x14062B9F8` | 16 | `xmmword_14062B9F8` | 108..123 | **B** | `movups` @`0x4C7D` |
| `0x14062BA08` | 4 | `dword_14062BA08` | 124..127 | **B** | `mov` @`0x4C6F` |
| `0x14062BA0C` | 4 | —（空洞） | — | — | **零引用** |
| `0x14062BA10` | 16 | `xmmword_14062BA10` | 6..21 | **A** | `movups` @`0x4C35` |
| `0x14062BA20` | 16 | `xmmword_14062BA20` | 22..37 | **A** | `movups` @`0x4C46` |
| `0x14062BA30` | 16 | `xmmword_14062BA30` | 38..53 | **A** | `movups` @`0x4C55` |
| `0x14062BA40` | 16 | `xmmword_14062BA40` | 54..69 | **A** | `movups` @`0x4C91` |
| `0x14062BA50` | 16 | `xmmword_14062BA50` | 70..85 | **A** | `movups` @`0x4C69` |
| `0x14062BA60` | 16 | `xmmword_14062BA60` | 86..101 | **A** | `movups` @`0x4CBB` |
| `0x14062BA70` | 4 | `dword_14062BA70` | 102..105 | **A** | `mov` @`0x4C5B` |
| `0x14062BA74` | 2 | `word_14062BA74` | **106..107** | **明文孤岛** | `movzx` @`0x4C3F` |

- 写点：**在已静态恢复的 .text 内全表为零**。上面 14 条指令全部是"源→栈"方向；`.text` 里不存在任何"→`0x14062B9C8..0x14062BA76`"的 `mov/movups/stos`。
  **但运行期实测证明这块内存会被 ini 加载器写入**（见 §2.3），写入者在被 Themida 虚拟化的 init 模块里，静态不可达。
- 三个 4 B 空洞（`0x62B9DC`/`0x62B9F4`/`0x62BA0C`）**零引用** —— 它们不是"保留字段"，
  而是 **3 个 20 B 字符数组被编译器按 4 B 对齐拉出来的填充**（见 §2.3 的真实结构）。

### 2.3 ★ 真实结构（静态布局 + 运行期实测共同确定）

把 §2.1 的地址台账与 `cs-runtime` 实测的字段表对齐，得到**唯一自洽**的结构
（这也是 ini `; Auto Update Settings` 那一组的 5 个键，逐一对应）：

| 符号地址 | 元素 | 长度 | 帧内偏移（XOR 后） | ini 键 | 实测值（本次 ini） | 默认值 |
|---|---|---|---|---|---|---|
| `0x14062BA10` | `char HostURL[100]` | 100 | 6..105（XOR 区 A） | `HostURL` | `"host.example.com"` | `"192.168.1.2"` |
| `0x14062BA74` | `WORD FTPPort` | 2 | **106..107（明文）** | `FTPPort` | `49 08` = 2121 | `15 00` = 21 |
| `0x14062B9F8` | `char FTPLogin[20]` | 20 | 108..127（XOR 区 B） | `FTPLogin` | `"loginuser"` | `"muonline"` |
| `0x14062B9E0` | `char FTPPasswd[20]` | 20 | 128..147（XOR 区 C） | `FTPPasswd` | `"passuser"` | `"muonline"` |
| `0x14062B9C8` | `char VersionFile[20]` | 20 | 148..167（XOR 区 D） | `VersionFile` | `"other.dat"` | `"version.dat"` |

对齐验证（三条独立线索同时成立，几乎不可能是巧合）：

1. **尺寸链闭合**：`0x62B9C8 +20 = 0x62B9DC`（+4 填充）`= 0x62B9E0`；`+20 = 0x62B9F4`（+4 填充）`= 0x62B9F8`；`+20 = 0x62BA0C`（+4 填充）`= 0x62BA10`；`+100 = 0x62BA74`；`+2 = 0x62BA76` —— 正好是我实测的**源区终点 174 B**，一个字节不差。
2. **帧序与内存序相反**：内存里 `VersionFile` 在最低地址、`HostURL` 在最高；帧里 `HostURL` 在最先。这是编译器对局部/全局结构的**逆序布局**，也解释了为什么 `sub_140004B90` 的 14 条装载指令地址是倒着走的（`0x4C35` 装 `BA10` 却写到栈上最高位 `v31[0]`）。
3. **`word_14062BA74` 为什么是唯一明文孤岛**：它是 `WORD`，代码用 `movzx` 读、**直接 `mov` 进帧、不参与 XOR**（`0x4C3F`）。实测 `49 08` = 2121 明文出现在 `frame[106..107]`，与此完全一致。

⇒ 前置文档和我上一版把这块叫「3 × 24 B 记录 + 100 B 尾块」是**结构描述正确、语义解释错误**：
真实语义是 **5 个 FTP 自动更新字段**，24 B 只是「20 B 数组 + 4 B 对齐填充」的表象。

**字段的定长语义（实测闭合，`CS-运行期抓帧.md` §3.5 截断表）**：5 个字段都是**有界拷贝 + 强制 NUL**，
超长时静默截断，不会越界污染相邻字段：

| 字段 | 容量 | 实测超长输入 | 实际落盘 | 结论 |
|---|---|---|---|---|
| `HostURL` | 100 | 110 × `H` | **99 × `H` + `\0`** | 最多 99 可见字符 |
| `FTPLogin`/`FTPPasswd`/`VersionFile` | 20 | 各 30 字节 | **19 字符 + `\0`** | 最多 19 可见字符 |
| `FTPPort` | 2 | 相邻串超长时 | 仍 `49 08` | **未被邻段溢出污染** |

> 这条把拷贝 API 也钉死了：行为等价于 **`strncpy_s(dst, cap, src, _TRUNCATE)`**（截到 `cap-1` 并补 NUL），
> **不是** `strcpy_s(dst, cap, src)`（后者溢出会 `dst[0]=0` 并触发 invalid parameter handler、默认 terminate），
> 也**不是** `strncpy(dst, src, cap)`（后者会写满 100 字节且不留 NUL，是经典溢出点）。
> ⇒ 原版**没有** §8 曾担心的溢出；`HostURL` 段最多出现 99 个非零字节，第 100 字节恒为 `\0`。
> **推论**：抓到帧里 region A 若出现 100 个全非零字节，那只可能是"恰好 99 字符 + 第 100 字节非零"的异常，
> 正常配置下永远有 NUL 兜底 —— 可用于校验抓帧是否被篡改。

### 2.4 邻接符号

| 地址 | 符号 | 引用点 | 读写 | 备注 |
|---|---|---|---|---|
| `0x14062B9B8` | （IDA 名 `Buffer`） | `0x4BC0` | 只读 | `sscanf` 的源，**最长 16 B**（`0x62B9C8-0x62B9B8`），正好放 `"1.05.91"`；实测证明它被 ini `Version` 填充 |
| `0x14062B990` | `dword_14062B990` | `0x1AB7`、`0x1F0C` | 只读 | AntiDDoS 日志开关（`==1` 才打） |
| `0x14062B994` | `dword_14062B994` | `0x4BDE` | 只读 | `==1` 时 JoinServer 回包先调 `sub_140001B10` 放行 IP |
| `0x14062B998` | `dword_14062B998` | `0x10A0E` | 只读 | `[SocketManager][Disconnect]` 日志开关 |
| `0x14062BA78` | `word_14062BA78` | `0x103CC` | 只读 | 作上限比较 |
| `0x14062BA7C` | `dword_14062BA7C` | `0x10C36` | 只读 | 惰性初始化标志 |
| `0x14062BA80` | `dword_14062BA80` | `0x10D75`、`0x10D84` | 只读 | — |
| `0x14062BC10` | `byte_14062BC10[112*n]` | `0x4BEC` … | 读（槽位 IP 串） | 独立数组 |

⇒ 这一整片（`0x62B8E0..0x62BC58`）落在 `.data` 的 BSS 尾巴里，**装载初值 0，之后由 ini 加载器按配置覆盖**。
所以「读多写零」只说明**写入者不在 .text**，不等于「永远是 0」——上一版据此推断"默认值只能是 0"是**错误外推**，
`0x14062B994`/`0x14062B998` 这些开关在真机上同样可能被 ini 赋成 1（实测未逐一验证，见 §8）。

---

## 3. 问题 3：这段数据是否可能来自 `.themida` 段解密

**判定：不是。** 三条独立证据：

### 3.1 地址不相交

`ConnectServerU.exe` 节表（pefile 实测，`ImageBase=0x140000000`）：

| 节 | VA | VirtualSize | PointerToRawData | SizeOfRawData | 覆盖 RVA 区间 |
|---|---|---|---|---|---|
| (无名) | `0x1000` | `0x1727F` | `0x1000` | `0x1727F` | `0x1000..0x1827F`（**.text 真身**，421 函数） |
| (无名) | `0x19000` | `0x90BC` | `0x19000` | `0x90BC` | `0x19000..0x220BC`（** .rdata 真身**，ini 键面/格式串全在此） |
| (无名) | **`0x23000`** | **`0x71A338`** | `0x23000` | **`0x508A00`** | **`0x23000..0x73D338`** ← 目标在此 |
| (无名) | `0x73E000` | `0x1644` | `0x52BA00` | `0x1644` | — |
| (无名) | `0x740000` | `0x4B088` | `0x52DA00` | `0x4B088` | — |
| (无名) | `0x78C000` | `0x1AC` | `0x579A00` | `0x1AC` | — |
| `.idata` | `0x78D000` | `0x1000` | `0x57AA00` | `0x1000` | — |
| `.rsrc` | `0x78E000` | `0x25A00` | `0x57BA00` | `0x25A00` | — |
| **`.themida`** | **`0x7B4000`** | `0x79E000` | `0x5A1A00` | `0x79E000` | **`0x7B4000..0xF52000`** |
| `.boot` | `0xF52000` | `0x4F5000` | `0xD3FA00` | `0x4F5000` | `0xF52000..0x1447000` |
| `.import` | `0x1447000` | `0x2000` | `0x1234A00` | `0x2000` | — |

- 目标 RVA `0x62B9C8` ∈ 第 3 节（`.data`），**距 `.themida` 起点 `0x7B4000` 还有 1.4 MB**。
- 该节 raw 区间 = `0x23000..0x52BA00`；`0x62B9C8 - 0x52BA00 = 0xFFFC8` ⇒ **落在 raw 之外 1 MB 处**。

### 3.2 该 RVA 在文件里**没有物理字节**

把所有节的 `(PointerToRawData, SizeOfRawData)` 拼起来正好严丝合缝铺到 EOF `0x1236A00`（无隐藏追加）：
`0x1000+0x1727F → 0x19000+0x90BC → 0x23000+0x508A00=0x52BA00 → … → 0x1234A00+0x2000=0x1236A00=EOF`。
⇒ RVA `0x62B9C8` **没有对应的文件偏移**。

> **订正前置文档**：旧文档里"静态读出来是 0xFF"**确实无法从磁盘复现**。
> 若按错误的 `offset = RVA` 直接读文件，会落到 `.themida` 的密文上（实测 `07 28 d3 56 8c 58 65 f6 …`，高熵、非 `0xFF`）。
> 若从运行进程读到 `0xFF`，那是**另一条路径的证据**（本轮未复现，见 §6「仍未证」）。

### 3.3 `VirtualSize ≫ SizeOfRawData` 是**原链接器签名**，不是转储器裁切

- `VirtualSize = 0x71A338` **非页对齐**（原始链接器输出特征）；`SizeOfRawData = 0x508A00` 页对齐。
- **带壳原件 `dump/ConnectServer.exe` 的第 3 节同样是 VA `0x23000` / VirtualSize `0x71A338`**，只有 `SizeOfRawData` 被 Themida 压成 `0x400`。
  ⇒ 这组 `VirtualSize` 是**加壳前的原始头**，Themida 只改了 raw 大小。
- 加壳后被打回原形的 `ConnectServerU.exe` 把 raw 恢复到 `0x508A00`，**但恢复不出 `0x52BA00..0x73D338` 这 0x211938（2.17 MB）** ——
  因为这 2.17 MB 在原始 `.data` 里本就是 `SizeOfRawData` 之外的 **BSS 尾部**，磁盘上从来没有内容。
- 交叉验证：`s20_unpacked/ConnectServerU.exe` 第 3 节 `VirtualSize=0x61A238 / SizeOfRawData=0x508A00`；
  `ConnectServerU_unlicense.exe` 第 3 节 `VirtualSize=0x61B000 / SizeOfRawData=0x508A00` —— 同样是 raw < vsize。

⇒ 按 PE 规范 `[VA+SizeOfRawData, VA+VirtualSize)` 由装载器**零填充**。
**目标区间在装载瞬间是 0x00**（不是 0xFF，也不是壳解密的产物），**但随后被 ini 加载器写入**（§2.3/§0.0 实测）。
—— 即：**"装载初值为 0"成立；"永远是 0"不成立**。这是上一版最大的推理错误。

### 3.4 为什么可以排除"Themida VM 把密文解到这段"

1. 壳 stub 位于 `.boot`（`0xF52000`，熵 **7.94**＝完全加密）与 `.themida`（`0x7B4000`，熵 **6.50**）。
   它的职责是把**被压缩的原 `0x23000` 节**还原到内存 —— 而 `.data` 的 BSS 尾巴本来就没有"被压缩的内容"可还原。
2. 实测反证：该段的 5 个字段**严格等于当期 ini 的 5 个键值**（改 ini → 帧字段整体改变）。
   壳不可能知道 ini 内容，⇒ **写入者是有业务逻辑的 ini 加载器，不是壳的通用解密循环**。
3. 该区的写入者确实不在 `.text`（§1.3 已证 `GetPrivateProfileStringA` 全镜像 0 调用点）⇒
   写入者位于**被 Themida 函数级虚拟化的 init 模块**。这与 §0.2-2 的"镜像代码不完整"判断一致。

> **上一版 §3.4 第 3 条（"如果 VM 会初始化这片，就没理由只初始化其中 174 B"）已作废**：
> 实际情况正是"只初始化这部分 5 个字段"，而 `dword_14062B990/994/998` 等开关是否被 ini 赋过值，
> 属于**另一个 ini 键面**（`AntiDDosLogs`/`DisconnectLog` 等），与本段的 FTP 五键无关，不能互相推断。

---

## 4. 问题 4：`version.dat` 的格式

**关键订正**：`version.dat` 这个**文件**在本 build 里从未被读取（§1 已实证），
真正被使用的只有它的**文件名**（16~20 B 的字符串，由 ini `VersionFile` 提供，20 B 定长字段）。
该文件名随 `C1 A8` 正文一起发给客户端，**由启动器拿去 FTP 上拉对应文件** ——
所以"`version.dat` 的格式"对服务端实现**完全无关**。

下面保留 `CMemScript` 方言的实证（`ServerList.dat` 对照），因为**若**将来要支持 `.dat` 配置，这就是唯一正确的写法。

### 4.1 `CMemScript` 词法器硬约束（实证，`0x14000EE90`）

| 约束 | 证据 |
|---|---|
| 分隔符 = 任意 `isspace()`（空格/Tab/`\r`/`\n`），另有 `\n` 单独跳过 | `while (isspace(C));` + `while (C == 10);` |
| 注释 = `//` 到行尾 | `if (C==47) { 读下一字节；若也是 47 → 吞到 '\n' }` |
| **EOF 哨兵 = 字节 `0xFF`** 或 `curpos >= filesize` | `if ((_BYTE)C != 0xFF) continue; return 2;` |
| 数字 token 允许 `[0-9]`、`-`、`.`、`*`，用 `atof` 存成 **float**（结构体 +280） | `(n42-45)>1 && n42!=42 && !isdigit()` + `atof` |
| 字符串 token 存入结构体 +284（256 B），遇到非数字结束符即切分 | `return a1 + 284` |
| **装载 1 秒超时**：`GetTickCount() - loadTick > 1000` 直接 **throw** | `sub_14000EE90` 开头 `throw (int*)&pExceptionObject` |

结构体布局（`CMemScript`，0x320 = 800 B，`sub_140016E18(0x320)` 分配）：

| 偏移 | 大小 | 字段 |
|---|---|---|
| +0 | 8 | vftable |
| +8 | 8 | buffer 指针 |
| +16 | 4 | buffer 长度 |
| +20 | 256 | 文件名（`strcpy_s(...,0x100,...)`） |
| +276 | 4 | curpos |
| +280 | 4 | 当前数字（float） |
| +284 | 256 | 当前 token 串 |
| +540 | 4 | 装载时刻 tick |
| +544 | ~256 | 错误消息（`"[%s] Could not open file"` / `"[%s] The file were not configured correctly"`） |

### 4.2 `CMemScript` 的真实 `.dat` 长相（实证样本，不是猜的）

**同款产品真实部署的 `ServerList.dat`**（`E:/MU单机/S20/MU-S20.2-3/ConnectServer/ServerList.dat`，472 B 原文）：

```
//======================================================================================================
//ServerCode   PasiveServer	ServerName         ServerAddress      ServerPort       ServerType
//PasiveServer
//0 PVP
//1 Non-PVP
//2 Gold-PVP
//3 Gold-Non-PVP
//ServerCode	PasiveServer	ServerName			ServerAddress		ServerPort		ServerType
19				0				"GameServerCS"		"127.0.0.1"			55919			"HIDE"
20				0				"һ���˵�����"		"192.168.0.100"			55901			"SHOW"
end
```

逐条对上 `0x140016000` 的读取序列（**这是 100% 实证的 MemScript 形态**）：

| `.dat` 列 | 解析调用 | 落点 |
|---|---|---|
| `19` | `GetNumber()` @`sub_14000F250` | `LOWORD(src[0])` |
| `0` | `GetNumberNext()` @`sub_14000F260` | `BYTE1(src[13])` |
| `"GameServerCS"` | `GetStringNext()` @`sub_14000F290` + `strcpy_s(...,0x20,...)` | 服务器名 32 B |
| `"127.0.0.1"` | `GetStringNext()` + `strcpy_s(...,0x10,...)` | 地址 16 B |
| `55919` | `GetNumberNext()` | `HIWORD(src[12])` |
| `"HIDE"`/`"SHOW"` | `GetStringNext()` + `strcmp(...,"SHOW")` | 可见标志 |
| `end` | `GetString()` 与 `"end"` 比较 → `break` | 结束 |

⇒ **`CMemScript` 方言 = 「行式、空白分隔、可带双引号、`//` 注释、`end` 收尾、数字 `atof`」**，
这与 MU 服务端经典的 `GameServerInfo - Common.dat` 同族（发行包内就有该文件，见 `.bak_吊炸天ini_20260906/`）。

### 4.3 三个候选格式（附可证伪点）

**候选 A ——「键值成对 + `end`」（最贴近 ini 的 Auto Update 语义）**

```
// version.dat
1
1.05.91
http://update.example.com/patch/
end
```

- 可验证点：若代码用 `GetNumber()→GetString()→GetString()` 三连读，反编译里应出现
  `while (GetToken()!=2)` 且循环体内 `src[0]=GetNumber()` 后紧接两次 `strcpy_s(...,0x20/0x10,...)`
  —— 与 `ServerList.dat` 的 `0x140016000` 同构。
- 证伪：本 build 找不到任何 `while(GetToken()!=2)` 的第二处实例（已知仅 `0x140016000`）。

**候选 B ——「`key = value` 行式」（ini 风格但走 MemScript）**

```
Version = 1.05.91
VersionFile = version.dat
UpdateURL = http://update.example.com/
end
```

- 可验证点：需出现 `strcmp(token,"Version")` 之类比较；词法器会把 `1.05.91` 当**数字 token**（`atof`→1.05），
  把 `=` 当普通字符——**`=` 不是分隔符**，所以 `key`/`=`/`value` 会被粘成一个 token ⇒ **此格式与词法器不兼容，基本可排除**。
- 这是一条"负向可验证点"：`CMemScript` 不做 `=` 分割，因此**它不是 ini 解析器**。

**候选 C ——「纯追加式版本记录表」（多版本兼容用）**

```
// code  name            ip              port  flag
1       S20-1           127.0.0.1       55901 SHOW
1       S20-2           127.0.0.1       55902 SHOW
end
```

- 可验证点：与 `ServerList.dat` 的列完全同构（`num / num / str32 / str16 / num / "SHOW"`）。
  若 `version.dat` 存在，最可能就是**另一张同 schema 的表**（例如"允许的客户端版本清单"）。
- 证伪：同样需要第二处 `0x140016000` 同构循环；未找到。

**给落地实现的建议**：不要猜 `version.dat`。若确需"版本门控"，直接复用已实证的 `ServerList.dat` 通道或 ini 的 `Version` 键语义即可。

> **2026-10-23 二次修订附注**：实测已证明上述三个候选**全部不适用** ——
> 服务端根本不打开 `version.dat`，它只是被**当字符串塞进 A8 帧**发给客户端（§2.3 / §5.1）。
> 三个候选保留在此仅作"若将来要支持 .dat 配置"的方言参考。

---

## 5. 问题 5：`C1 A8` 正文的完整生成算法（实测闭合）

### 5.0 判定

**不需要、也无法通过 `version.dat` 影响正文**——正文由 **ini 的 5 个键**在启动时生成。
上一版"正文是 BSS 全 0 / 192 字节里 162 全零"的结论**已作废**，以下为实测闭合版。

因果链（**修订后**）：

```
A8 正文 162 B
   ↑ 生成自
0x14062B9C8..0x14062BA75（.data，174 B 源区，5 个字段）
   ↑ 由谁填充
ini 加载器（位于 Themida 虚拟化 init 模块，静态不可达）
   ↑ 读什么
.\ConnectServer.ini 的 [ConnectServerInfo] 五个键：
   HostURL / FTPPort / FTPLogin / FTPPasswd / VersionFile
```

### 5.1 字段表 + 生成算法（可直接照此实现）

输入（ini，10 个值都可以空/缺省）：

| 字段 | 缓冲 | 定长 | 缺省值 |
|---|---|---|---|
| `HostURL` | `0x14062BA10` | 100 | `"192.168.1.2"` |
| `FTPPort` | `0x14062BA74` | 2（WORD） | `21` |
| `FTPLogin` | `0x14062B9F8` | 20 | `"muonline"` |
| `FTPPasswd` | `0x14062B9E0` | 20 | `"muonline"` |
| `VersionFile` | `0x14062B9C8` | 20 | `"version.dat"` |
| `Version` | `0x14062B9B8` | 16 | `"1.05.91"` → `sscanf` 得 `1,5,91` |

生成（`key = {FC,CF,AB}`，**每段相位从 0 重起**）：

```python
KEY = b'\xFC\xCF\xAB'

def xor(b): return bytes(c ^ KEY[i % 3] for i, c in enumerate(b))

def fit(s, cap):
    """实测行为：有界拷贝 + 强制 NUL（等价 strncpy_s(..., _TRUNCATE)），最多 cap-1 个字符"""
    return s[:cap - 1].ljust(cap, b'\0')

frame = bytearray(168)
frame[0:3] = b'\xC1\xA8\x05'
frame[3:6] = bytes([v1, v2, v3])                     # sscanf(Version,"%u.%u.%u")
frame[6:106]   = xor(fit(HostURL, 100))               # XOR 区 A，相位 0 起
frame[106:108] = FTPPort.to_bytes(2, 'little')        # 明文，不加密
frame[108:128] = xor(fit(FTPLogin, 20))               # XOR 区 B，相位 0 起
frame[128:148] = xor(fit(FTPPasswd, 20))              # XOR 区 C，相位 0 起
frame[148:168] = xor(fit(VersionFile, 20))            # XOR 区 D，相位 0 起
```

> **长度语义（实测，2026-10-23）**：`fit()` 必须截到 `cap-1` 并补 NUL，不是简单 `ljust/[:cap]`。
> 实测 `HostURL`=110 字符 → 帧内 **99 字符 + `\0`**；20 B 字段=30 字符 → **19 字符 + `\0`**；
> 相邻字段不被污染，`FTPPort` 也不受超长串影响。详见 §2.3 的截断表。

> **不必再测 99/100 边界**（`cs-runtime` 2026-10-23 结论，我确认）：`min(len, cap-1)` 在 `len=99` 与 `len=100` 上
> **都返回 99**，两者在帧里**不可区分**。真正的边界是 `cap-1` 与 `cap`，而 110→99 与 30→19 两个超长点已经把规则钉死。
> （唯一还有区分度的边界在 `FTPPort`：它是 `WORD`、不走截断，`2121` vs `21210` 取决于 ini 读取用的是 `atoi` 还是 `strtoul`
> —— **该点未证**，不要写死。）

**实测逐字节复算结果**（`_probe_cs/_verify_frame.py`，对照 `CS-运行期抓帧.md` §3.5 的 hexdump）：

```
seg0 -> "host.example.com" + 0x00×84    ← HostURL
[100..101] 明文 u16LE = 2121            ← FTPPort
seg1 -> "loginuser"                     ← FTPLogin
seg2 -> "passuser"                      ← FTPPasswd
seg3 -> "other.dat"                     ← VersionFile
与"纯 key 循环"不同的字节数：67 / 162   （证明并非纯 key 循环）
```

### 5.2 三个"看起来像"的假象（上一版栽在这里）

| 假象 | 真相 |
|---|---|
| 静态读该区间得到 0xFF / 高熵 | 该 RVA **无文件背书**，`offset=RVA` 直读会落到 `.themida` 密文；静态根本看不到真值 |
| `.text` 里找不到写点 | 写入者在 **Themida 虚拟化 init 模块**（`GetPrivateProfileStringA` 全镜像 0 调用点即为佐证） |
| 内容长度刚好 100/20/20/20 像"保留块" | 实际是 **`char[100]` + `WORD` + `char[20]×3`** 的真实字段 |

> 反过来说，**结构（100 + 2 + 20 + 20 + 20、段内相位重启、2 B 明文孤岛）从静态就能推对**，
> 这也是为什么实测帧一拿到就能逐字节解释 —— 静态结构 × 运行期取值 = 完整答案。

### 5.3 【作废】上一版的"零正文期望帧"

上一版曾给出一份"BSS 全零 ⇒ 正文 = 纯 `FC CF AB` key 循环"的 168 B 期望帧。
**该帧在真机上不会出现**（真帧见 `CS-运行期抓帧.md` §3.5 与本文 §5.1）。

它只在**一个假想条件下**成立：`HostURL`/`FTPLogin`/`FTPPasswd`/`VersionFile` 全为空串、`FTPPort=0`
（ini 里显式写空，且不走缺省值 —— 而实际缺省值是 `192.168.1.2`/`21`/`muonline`/`version.dat`，**不可能为空**）。
保留此说明仅用于**提醒后来者**：不要把"静态读不到"当成"运行时为 0"。

### 5.4 抓帧校验不变量（可用于 self-test 断言）

任何**原版**发出的 `C1 A8` 帧都满足以下 4 条。前三条是弱检查，**第 3 条**（`cs-runtime` 提的结构性检查）最强 ——
它能抓住"整段连续相位"和"FTPPort 也被 XOR"这两类长度检查抓不到的实现错误。

| # | 不变量 | 能抓到什么 |
|---|---|---|
| 1 | `frame[1] == 0xA8`（= 168，帧总长） | 帧长错误 |
| 2 | 解 XOR 后：A 段必有 `\0` 且位置 ≤99；B/C/D 各段长度 ≤19 | 截断规则写错（如用 `[:cap]` 会满 20 / 满 100 无 NUL） |
| 3 | **`frame[106..107]` 必须是明文 `FTPPort` 的 u16LE，且等于 ini 的 `FTPPort`；同时它左右两侧的 XOR 相位各自从 0 重起（解出来是 `…FC CF \| FC…`）** | **把 FTPPort 也 XOR 了 / 用整段连续相位（差 1~2 字节）—— 长度检查全部会漏过，这条必抓** |
| 4 | 解出的 5 个字段与当期 ini 逐字段相等（`FTPPort` 按数值比） | 字段顺序/偏移错位（如 A/B 段互换） |

> 实测样例：`frame[106..107] = 49 08` = 2121，对应 ini `FTPPort = 2121`（`CS-运行期抓帧.md` §3.5）。

---

## 6. 问题 6：`Version` / `VersionFile` 与 `0x14000DB00` 的关系

### 6.1 `0x14000DB00` 是什么

```c
int sub_14000DB00(char *Buffer, char *Format, ...)
{
  va_start(va, Format);
  v4 = sub_14000DAF0();                                  // 取 locale 数据
  return _stdio_common_vsscanf(*v4 | 1LL, Buffer, -1, Format, nullptr, va);
}
```

⇒ **它只是 `vsscanf` 的薄封装**（第 3 个参数是 `-1` = `size_t` 全 1，即"不限长度"）。它**不是** `"%u.%u.%u"` 的解析器。

### 6.2 `sub_140004B90` 里的真实调用（反汇编实证）

`sub_140004B90` 头部（`ConnectServerU.exe` RVA `0x4B90`）：

```
0x4bb9  lea rcx, [rip+…]   -> 0x1C748   ;  "%u.%u.%u"
0x4bc0  lea rdx, [rip+…]   -> 0x62B9B8  ;  g_VersionText（16 B 文本缓冲，BSS）
0x4bcd  call 0xDB00                     ;  sub_14000DB00(Format?, Buffer?) —— 见下
```

> 参数方向以伪码为准：`sub_14000DB00(Buffer, Format)` 的第 1 形参是**被扫描的字符串**、第 2 形参是**格式**。
> 现场 `rcx = 0x1C748 = "%u.%u.%u"`（格式）、`rdx = 0x62B9B8`（文本）。
> ⇒ 等价于 `sscanf(g_VersionText, "%u.%u.%u", &v25, &v24, &v23)`，**与"Buffer/Format"命名顺序相反，以实际寄存器为准。**

于是：

```c
sscanf(g_VersionText /*0x14062B9B8*/, "%u.%u.%u", &v25, &v24, &v23);
if ( a1[3]==v25 && a1[4]==v24 && a1[5]==v23 )  → 回 4 B（16909505）
else                                          → 回 168 B（C1 A8 帧）
```

- `frame[3..5]` = `sscanf` 解析出的三元组。
- `"%u.%u.%u"` 字面量在 `.rdata` 的 `0x1C748`（实测字节 `25 75 2E 25 75 2E 25 75 00` = `%u.%u.%u\0`）。

### 6.3 三元组的来源（已由实测确证）

**从 ini 的 `Version` 字符串经 `sscanf` 解析**。链条：

```
.\ConnectServer.ini   Version = 1.02.03
        │  ini 加载器（Themida 虚拟化 init 模块，静态不可达）
        ▼
0x14062B9B8  char[16]  g_VersionText = "1.02.03"
        │  sscanf(g_VersionText, "%u.%u.%u", &v25,&v24,&v23)   @0x4BC0 / call 0xDB00
        ▼
v25=1, v24=2, v23=3   →  帧头 frame[3..5] = 01 02 03
```

**双向实测验证**（`CS-运行期抓帧.md` §3.5）：

| ini `Version` | 帧头 `frame[3..5]` | 说明 |
|---|---|---|
| `1.02.03` | `01 02 03` | 改 ini → 帧头随之变，证明链路成立 |
| 缺省（键留空/不写） | `01 05 5B` | = `1, 5, 91`，即缺省值 `"1.05.91"` |

⇒ 两件事同时被证死：
1. **`sscanf` 必然成功**（缺省值 `"1.05.91"` 非空，所以永远有 3 个数字）——
   上一版担心"`Version` 为空 ⇒ `v25/v24/v23` 是未初始化栈值 ⇒ 帧头随机"**不成立**：
   该键的缺省参数本身就是 `"1.05.91"`，`GetPrivateProfileString` 在键缺失/为空时**返回缺省值**。
2. `VersionFile` / `version.dat` 与帧头**无关**；`VersionFile` 只贡献帧体最后 20 B 的**文件名字符串**（§2.3）。

**结论**：版本三元组 = `sscanf(ini.Version, "%u.%u.%u")`（**实证**，不再是强推断）。

---

## 7. 「能不能用 `version.dat` 影响 A8 帧」判定

| 判定项 | 结论 | 理由 |
|---|---|---|
| 服务端会不会**打开** `version.dat` | **不会** | `0x14000ED70` 全库唯一调用者是 `ServerList.dat` 加载器；`version.dat` 字面量零代码引用 |
| `version.dat` 的**文件内容**有无影响 | **无** | 从不打开 |
| `version.dat` 的**文件名**有无影响 | **有，影响帧体最后 20 B** | ini `VersionFile` → `0x14062B9C8` → `frame[148..167]`（实测 `other.dat` / 默认 `version.dat`） |
| 想改 A8 正文该改什么 | **改 ini 的 5 个键** | `HostURL`/`FTPPort`/`FTPLogin`/`FTPPasswd`/`VersionFile`，算法见 §5.1 |
| 想改帧头 3 字节该改什么 | **改 ini 的 `Version`** | `sscanf("%u.%u.%u")`，实测双向验证 |

**至此 Q5 完全闭合**：不需要"重建 version.dat"这种操作；A8 帧的 168 字节**全部可由 6 个 ini 键确定性算出**，
且已在真机上改 ini 交叉验证过两个不同配置。

> **避免混淆（2026-10-23 实测旁证）**：`C1 A8` 走的是**版本不匹配**分支，回帧后连接**保持打开**、可继续交互
> （`CS-运行期抓帧.md` §3.5）。真正的"踢 + 封禁"是另一条路径 —— `0x01 FF`（`CGHardwareIdRecv`）摘要校验失败时
> 直接断连并写 `[AntiDDos][BannedManualIP][Type:4]`。**两者不要混为一谈**：`version.dat` / `VersionFile`
> 与封禁无关（它只是发给客户端的文件名），版本不匹配也**不会**触发 ban。
>
> 实测细节：`C1 A8` 回完之后**同一条连接可以继续正常收发** —— `cs-runtime` 在同一会话里依次跑通了
> `A8（不匹配）→ 0x05（匹配版）→ F4 06（列表）`。⇒ 它**是"告知"而不是"惩罚性断连"**，
> 实现里不要在这条路径上加 `Dispose()`。

### 7.1 ★ 重写版的**有意差异**（不是 bug，勿按本文 §5.1 默认值去"修正"）

| 项 | 原版（本文取证对象） | 重写版 `S21-ConnectServer` | 性质 |
|---|---|---|---|
| `Version` 键未配置时 | 走 `GetPrivateProfileString` 的缺省参数 `"1.05.91"` ⇒ 帧头 `01 05 5B` ⇒ **几乎必然与客户端不符** ⇒ 回 `C1 A8` | **闸门关闭**（只记日志，不回 A8） | **有意差异**，已在 `ConnectServerOptions.cs` 与 `ConnectServer.ini` 注明 |
| 理由 | 原件照抄会把这个私服的所有客户端拦在选服页（客户端版本几乎不可能是 `1.05.91`） | 默认放行，需要保真时手填 `Version = 1.05.91` | — |

> ⇒ **本文 §5.1 的"默认值"列描述的是原版行为，不是重写版应取的规格。**
> 需要 1:1 复现原版拦人效果的部署，请在 ini 里显式写 `Version = 1.05.91`；
> 其余 5 个字段（`HostURL`/`FTPPort`/`FTPLogin`/`FTPPasswd`/`VersionFile`）的默认值与生成算法**照抄即可**。

---

## 8. 「仍未证」清单（二次修订后）

| # | 状态 | 未证项 | 缺什么才能证 |
|---|---|---|---|
| — | ~~已证~~ | ~~`0x62B9C8` 运行期是 0 还是别的~~ | **已闭合**：实测为 ini 的 5 个字段值（§2.3/§5.1） |
| — | ~~已证~~ | ~~`g_VersionText` 是否来自 ini `Version`~~ | **已闭合**：改 ini → 帧头随之变（§6.3） |
| — | ~~已证~~ | ~~168 B 分支是否真会走到~~ | **已闭合**：`C1 06 05 09 09 09` → 实测回 168 B |
| — | ~~已证~~ | ~~`HostURL`/20 B 字段超长时的截断或溢出~~ | **已闭合（2026-10-23 三次修订）**：有界拷贝 + 强制 NUL，100 B 段最多 99 字符、20 B 段最多 19 字符，**无越界**；等价 `strncpy_s(...,_TRUNCATE)`。详见 §2.3 截断表 / §5.1 `fit()` |
| 1 | 未证 | 前置文档"静态读出来是 0xFF"的确切来源 | 其原始取证脚本；本轮按 `offset=RVA` 复现得到 `.themida` 密文，运行期实测也非 0xFF。**已不影响任何结论** |
| 2 | 未证 | **写入者指令**（具体是哪条 `strncpy_s`/`memcpy`、在哪个函数） | Themida 虚拟化 init 模块内部；需动态写断点。**行为已由 §2.3 截断实测反推出 API 家族**，只剩"地址定位"未证 |
| 3 | 未证 | `0x14000DB00` 调用点 `rcx/rdx` 与 IDA 形参名的严格对应 | 需 IDA 侧确认形参顺序（本文按寄存器实读判定；实测帧头正确，反向印证了判定） |
| 4 | 未证 | `dword_14062B990/994/998` 等开关是否也被 ini 赋值 | 需针对性改 `AntiDDosLogs`/`DisconnectLog` 实测（本文只证明它们是可写的 .data） |
| 5 | 未证 | `VersionFile` 是否在**别的** server（GameServer/JoinServer）里有读取点 | 需对 `GameServerU.exe` 做同样的字面量 xref 扫描（本轮未做） |
| 6 | 未证 | `Version` 的字面量默认值 `"1.05.91"` 是编译期常量还是 ini 模板 | 需换一套发行包对比（`S17/S18/S21` 的 ConnectServer.ini 是否同值） |

> ~~原 #4「超长值截断/溢出」~~ **已关闭**：2026-10-23 `cs-runtime` 实测 110 字符 / 30 字节输入，
> 结果为 99+NUL、19+NUL，无越界（见 §2.3 截断表）。

---

## 9. 顺带产出：`dump/` 缺配置文件（**二次修订：结论部分作废**）

排查 `version.dat` 时记录的事实仍然有效，但**推论已被实测否证**：

| 事实 | 证据 | 状态 |
|---|---|---|
| `dump/` 目录里 **没有 `ConnectServer.ini`** | `ls dump/*.ini` 只有 `DataServer.ini` | ✅ 仍成立 |
| `dump/` 目录里 **没有 `ServerList.dat`** | `ls dump/*.dat` 空 | ✅ 仍成立 |
| 这些配置被**人工移走**到了 `./.bak_吊炸天ini_20260906/` | 该目录（`Sep 24 09:13`）内含 4 个 ini + `GameServerInfo - Common.dat` | ✅ 仍成立 |
| ⇒ **这就是"起跑即退出"的原因** | 实测：`ConnectServerU.exe`/`unpacked_ConnectServer.exe` 在**配置与 11 个 DLL 齐全**的 CWD 下仍 10 ms 退出，退出码 `0xC0000026`(STATUS_INVALID_DISPOSITION) / `0xFC12A652`；无 `LOG/`、不监听 ⇒ **坏 dump**：EP 仍指向 `.themida`/`.boot` 而非真实 OEP | ❌ **作废** |

**订正后的正确结论**：
- `dump/ConnectServerU.exe`、`dump/unpacked_ConnectServer.exe`、`dump/s20_unpacked/*` 都是**不可运行**的转储产物
  （入口点没有真正解到 OEP）。任何"补 ini / 换 CWD / 补 DLL"的尝试都救不活它们。
- **能跑的只有 `dump/ConnectServer.exe` 原件**（Themida 自己完成解壳），它在缺 ini 的 `dump/` 下也能起
  （ini 缺失 ⇒ `GetPrivateProfileString` 返回缺省值 44405/55557，这条"CWD 相对 + 缺省回退"的判断本身是对的）。
- 我这条线索对**运行期任务无用**，但保留在此作为"为什么不能拿 U 版做运行期取证"的记录。

---

## 10. 复现脚本（原 `_功能面对照/connect/_probe_cs/`，现 `docs/缺口台账/探针存档/_probe_cs/`，全部以仓库根为 CWD 运行）

| 脚本 | 用途 |
|---|---|
| `_verify_frame.py` | **对 `CS-运行期抓帧.md` §3.5 的 hexdump 独立复算 XOR**（本文 §5.1 的复核依据） |
| `_cs_probe.py` | 伪码库正则检索（`python _cs_probe.py '<regex>' [ctx] [limit]`） |
| `_cs_pe.py` | 节表 + RVA→文件偏移 + 目标字节 |
| `_cs_rip.py` / `_cs_refs.py` / `_cs_last.py` | 字节级 `disp32` rip 相对引用扫描 |
| `_cs_strref.py` | `.rdata` 字符串被引用比例普查 |
| `_cs_iat3/4/5.py` | IAT 槽引用普查（capstone 版 / 字节级 `FF 15` 版） |
| `_cs_cov.py` | 各节"指向 .rdata 的 disp 命中 / 随机期望倍数"（判定 .themida 是否含真代码） |
| `_cs_xref3.py` | 按函数入口在指定节内反汇编求 xref |

> 说明：这些脚本是一次性探针，已归入 `docs/缺口台账/探针存档/_probe_cs/`，结论已在正文给出，脚本仅用于复核。
