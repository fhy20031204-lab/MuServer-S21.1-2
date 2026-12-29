# S21 DataServer × 多赛季 逐函数对照 · 子 agent 作业规范

主侧 = 本仓 **S21 .NET 8 重写 DataServer**（`E:\MU单机\S20S21服务端逆向\S21-DataServer\src\...`）。
对手 = `E:\IGCN S21` 内**四套真实赛季源码** + 本仓 **S21 原版二进制伪码**。

| 侧 | 语料根 | DS 目录 | 形态 |
|---|---|---|---|
| s95 | `E:\IGCN S21\IGCN-S9.5-完整版\zSources` | `DataServer/` | IGCN 血缘，大 switch，`printf` 拼串 + `CQuery` |
| s12 | `E:\IGCN S21\Sources S12` | `DataServer/DataServer/` | IGCN 血缘，同族 |
| s13 | `E:\IGCN S21\emulador-muemu-s13\source-files` | `DataServer/DataServer/` | 独立血缘，一功能一类，`EXEC WZ_*` 列绑定 |
| s16 | `E:\IGCN S21\参考-S16-Legend` | `Server_Link/` | 独立血缘，**只有 ServerLink**：表驱动 + MySQL `PrepareStatement(QUERY_*,"SQL")`，SQL 正文在 `Common/MuDatabase.cpp` |
| native | 本仓 `reverse-artifacts\analysis_outputs\` | — | `ds_headmap_full.json`（head→helper+SQL）、`ds_decomp.json`（`funcs[].ea`/`pseudocode`/`sql`）、`ds_all_functions.c`（grep `sub_XXXX` 取全文） |

## 一、判据（铁律）

1. **只看整体功能与结构**：读写什么表/列/内存态、做什么校验与门控、分支行为、回帧内容语义、失败/事务路径。
2. **内码与寄存器值不得作为对应依据，也不得作为差异依据**：head/sub/码号/常量/枚举/寄存器编号/临时变量号/语句顺序
   —— 这些不同而功能结构等价 ⇒ 判 `一致`。卡片里的 `heads_locate_only`、`head_cases_hint` **只是定位路标**。
3. **跨季对应锚的优先级**：同一存储过程名 > 同一业务动作（读写的表/内存结构/回帧职责）> 同名或近名函数 > 结构等价。
   S16 是 MySQL 方言、表名与 MSSQL 完全不同；**按业务动作对应，不按表名字面**。
4. **职责归属差异不算缺失**：公会/好友/组队匹配在 S9.5/S12 属 EXDataServer 角色（`EDSprotocol.cpp`）、
   在 S13 属 `ESProtocol/CSProtocol`、在 S16 属 ServerLink 本体、在 S21 属 DS 的 0xE0 —— 归属不同是架构演进，不是漏实现。
5. **旧季自身的 bug 只写进 `diff` 一句**，不写 `todo`、不计 `defects`。
6. 注释（`note`、旧季中文注释）**是线索不是判据**，必须回源码/伪码核对。源码乱码（cp1252/GBK）按代码结构判读，不因此判"证据不足"。

## 二、native 的裁定地位

S21 原版二进制**裁定本季行为**；旧季只提供职责蓝本。

- 旧季没有该职责，但 **native 伪码有** ⇒ 主侧若忠实还原 native ⇒ 判 `一致`（并在 `note` 写"旧季无对应，与原版一致"）。
- 旧季和 native 都没有 ⇒ 判 `我们多实现`（主侧新增能力）。
- 只有 native 也缺、旧季也缺、又缺关键证据（真机帧/未反编译函数/表结构）⇒ 才判 `证据不足`，并**点名缺哪份证据**。

## 三、逐函数判定枚举

| `verdict` | 含义 |
|---|---|
| `一致` | 与对手（某季或 native）语义等价 |
| `有差` | 找到对手且**整体结构或功能语义**确有不一致（数据/列/门控/分支/回帧/事务） |
| `我们多实现` | 旧季与 native 都没有 |
| `旧季无对应` | 该职责只在本仓 .NET 设施里存在（宿主装配、自检台架、结构化日志、帧捕获等） |
| `证据不足` | 疑似对手但缺关键证据，必须点名缺什么 |

`severity` 仅 `有差` 时填：`高`＝可被外部输入触发或破坏数据一致性；`中`＝特定条件下出错或语义分叉；`低`＝健壮性/可维护性。

## 四、读法（控制调用次数）

1. 先读卡片：`cards\DSMxx.json`。`our_files[].functions[]` 是你要逐条判的主侧函数（`key` 必须**逐字**输出，含 `@行号`）。
2. 按 `abs` + `line..end_line` 读主侧函数体。
3. 从 `candidates.s95/s12/s13/s16` 里挑真正的同构对手（`why` 给了配对理由）；挑不到就去同族文件找。
4. 需要 native 时：先看 `native_refs`（head→helper 函数与登记 SQL），再按 `ds_decomp.json` / `ds_all_functions.c` 补读函数体。
5. **一个 key 一条判定，不许漏、不许合并**。工具调用硬上限 28 次；第一件事就写全 key 骨架（`note="待判"`），之后每判 6~8 条整份重写。

## 五、输出

写 `shards\DSMxx.json`（UTF-8 无 BOM，不要 Markdown 围栏）：

```json
{
  "batch": "DSM01",
  "verdicts": {
    "S21-DataServer/src/Handlers/CQueryManagerHandler.cs::CQueryManagerHandler::Fetch@120": {
      "s95":  {"keys": ["DataServer/DSprotocol.cpp::CDataServerProtocol::ProtocolCore"], "verdict": "一致", "diff": "", "evidence": "DataServer/DSprotocol.cpp:1326"},
      "s12":  {"keys": ["..."], "verdict": "一致", "diff": "", "evidence": "DataServer/DataServer/DSprotocol.cpp:1331"},
      "s13":  {"keys": ["..."], "verdict": "有差", "diff": "缺空结果集哨兵支", "evidence": "DataServer/DataServer/QueryManager.cpp:88"},
      "s16":  {"keys": [], "verdict": "旧季无对应", "diff": "ServerLink 无该职责", "evidence": ""},
      "native": {"verdict": "一致", "evidence": "ds_decomp.json#sub_1400210D0", "diff": ""},
      "overall": "有差", "severity": "中",
      "note": "做什么 + 结论 + 影响（中文 20~80 字）",
      "todo": "S21-DataServer/src/...:行 要改什么（仅 overall=有差 时填）"
    }
  },
  "defects": [{"file": "S21-DataServer/src/...", "line": 120, "severity": "中", "title": "…", "detail": "…"}],
  "stats": {"functions": 33, "一致": 0, "有差": 0, "我们多实现": 0, "旧季无对应": 0, "证据不足": 0}
}
```

- `overall` 取最差不算码值：`有差 > 证据不足 > 我们多实现 > 一致 > 旧季无对应`；
  某季 `旧季无对应` 而另一季或 native 有真对手 ⇒ 不得据此压成 `旧季无对应`。
- `evidence` 写 `相对路径:行号`（旧季）或 `ds_decomp.json#sub_XXXXXXXX`（native）。
- `defects` 只登记**主侧真实缺陷**（越界、空引用、SQL 拼接/参数错位、长度未校验、资源泄漏、竞态、吞异常、回包偏移错）。
- 只读：不修改任何源码，只写自己那一份 shard。

## 六、完成标志

最后一次回复只输出一行：`DONE <DSMxx> <函数条数> <有差条数>`
