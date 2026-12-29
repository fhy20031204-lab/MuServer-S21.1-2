#!/usr/bin/env python3
"""GS 提交前检查门 —— 把「已经造好的尺子」接进流程，让它们**会被跑**。

为什么有这个工具（第三十轮自己挂的头号账，两笔）：

  ① 「**工具建了没人跑，等于没建**」—— 第三十轮新造了 `gs_size_census.py` /
     `gs_zeroref_census.py` / `文档/tools/doc_index_diff.py` 三件机器门，但**没有任何自动化调用**。
  ② 「**能重生成 ≠ 会被重生成**」—— `docs/gs_coverage_ledger.tsv` 本轮实测**落后三轮**
     （`0x24/0x32/0x33/0x34` 升档未跟），而工具一直有能力重生成它。

  ⇒ 这两笔是同一个病的两面：尺子造好放在抽屉里。本工具把它们串成一条，挂到提交前。

检查项（★ 退出码即门）：

  G1 规模账          `tools/gs_size_census.py`              —— 六组小计 + **成员差集**必须闭合
                                                             + **代码地图 §二 逐文件行**必须与磁盘直出逐行相等
                                                             （第四十三轮补；读不到 §二 **判失败不跳过**）
                                                             + ★ 09-22 梳理轮补：**§二 标题总数 / 六组小计
                                                             与占比 / 三套台架合计** 三类数一并比对
  G2 零引用 + §六    `tools/gs_zeroref_census.py`           —— ★ 09-22 起**分两半**（见下「G2 的界线」）
  G3 文档索引差集    `文档/tools/doc_index_diff.py`          —— ★ **四条判据全过才 0**：
                                                             ① 范围内 md 逐份已登记
                                                             ② §一·五 承载行三元组 == 工具直出
                                                             ③ 表格行不得断行（09-22 梳理轮新增）
                                                             ④ 不得含非法控制字节（同上；⚠ CR/TAB 除外）
  G4 覆盖对账        `tools/gs_gap_reconcile.py`            —— 主档 + overlay 证据/用例必须成立
  G5 台账新鲜度      `tools/gs_gap_reconcile.py --tsv`      —— 直出结果必须与仓内台账**逐行一致**
  G6 根 README 承载行 `文档/tools/carrier_sync.py`           —— ★ 09-22 新增：「全仓 N 个 `.cs`」那一行的
                                                             四分项 + 总数 + **成员级闭合等式** 须逐位 == git 直出
  G7 文档断言存在性   `tools/gs_doc_claim_gate.py`           —— ★ 2026-09-23 第七十七轮新增（**治 G1~G6 的盲区**）：
                                                             主档 `docs/gs_doc_claims.tsv` 逐行校「§四/§七/§十 说某处
                                                             仍写着 X ⇒ X 必须真在该处」。**双向**：C 系列锁「仍开缺陷
                                                             必须还开着」（修好了就红 ⇒ 逼你同轮回改登记）、R 系列锁
                                                             「已落地修复与部署件必须还在」（回退了就红）。
                                                             ★ 落的是第七十五轮留下的**候选判据 ②**，此前无人拍板。
  G9 采集账域口径     `tools/gs_domain_audit.py`              —— ★ 2026-10-17 刀 0 新增（**治 wire/内码两域混用**）：
                                                             `docs/gs_client_upstream_observed.tsv` 的 `internal_code`
                                                             必须 == `ClientCodeRemap.Normalize(code)`；语义列必须 ==
                                                             台账同内码行；`orig_has_case` 必须 == 内码 ∈ 136 case 集。
                                                             ★ 病根：wire 码与内码同数字不同义，采集账曾 **9/15 张冠李戴**
                                                             （wire 0x00 是拾取、wire 0x0E 才是聊天）。
                                                             口径唯一源 = `src/ClientCodeRemap.cs`（不复制第二份表）。
  G10 跟踪口径闭合    `tools/gs_track_parity.py`              —— ★ 2026-10-17 UDP 心跳刀新增（**治「磁盘有、git 无」**）：
                                                             各服务目录的 `*.cs` 磁盘集合必须 == `git ls-files` 集合。
                                                             ★ 病根：G1 的口径是「已跟踪 + 未跟踪未忽略」（84），
                                                             G6 的口径是 `git ls-files`（83）—— **两把尺子相差一格，
                                                             九个门没有一个去比它**。差的那一格是
                                                             `src/TransportCipher.cs`（330 行，GS 线路密码层的唯一实现），
                                                             从落盘起就没进过 `git add`，而门全绿。
                                                             同类第二例由本门当场抓出：`CPKLimitHandler.cs` → `CPkLimitHandler.cs`
                                                             的大小写改名（Windows 上不可见，git 索引停在旧写法）。
                                                             ⚠ 大小写改名按 case-twin 单列，不混进「未跟踪」。

  ⚠ **G2 的界线（09-22 梳理轮改过，原文照抄在下方以防被"修正"回去）**：
    本工具此处**原来无条件 `ok = True`**，注释写「面：退出码不参与判定」，引的理由是
    `gs_zeroref_census.py` 自述「退出码恒为 0 —— 是面不是门；是否合格由人判」。
    ★ 那个 `ok = True` 有两个问题：① 它把工具**后来**加上的承载行门整个吃掉（账实不符也显示通过）；
      ② 它把「数值是面」误推成「这个工具的一切都别判」。
    现收窄成一条精确界线：**没有可辩护阈值的量不判（有多少项 = 面，由人判）；
    有可辩护阈值的判（文档写的数 == 工具直出 ⇔ 相等或不等，这就是阈值）**。
    第三十一轮「硬给它编一个阈值等于凭空发明判据」那句话**仍然成立** —— 本轮没有发明阈值，
    只是拿走了那个吞掉退出码的 override。

  ⚠ **G4 为什么要额外看 stdout**：`gs_gap_reconcile.py` 对「overlay 证据文档不存在」与
    「overlay 声明的集成用例方法不存在」两处**只打印 ⚠ 而不置非零**（工具自带注释写的是
    「不许虚报覆盖」，但它不把这句话做成门）。本工具补上这一段：这两句出现即判失败。

  ⚠ **G5 为什么用「逐行」而不是「逐字节」**：台账 `.tsv` 未进 `.gitattributes`（本仓只把
    `S21-GameServer/Data/**` 钉成 binary），因此工作树的行尾随 `core.autocrlf` 走。
    逐字节比对会在 `autocrlf=false` 的机器上**永久假红**。逐行比对表达的是真正的语义
    ——「台账内容 == 工具此刻会直出的内容」—— 且能直接报出漂的是哪几行。

用法：
  python S21-GameServer/tools/preflight.py              # 跑全部，人读输出
  python S21-GameServer/tools/preflight.py --quiet      # 只出结论（供 hook 用）
  python S21-GameServer/tools/preflight.py --install-hook   # 装进 .git/hooks/pre-commit
  python S21-GameServer/tools/preflight.py --list       # 列出检查项

  环境变量 `PREFLIGHT_SKIP=1` ⇒ 整门放行（应急逃生口；**不要**改用 `git commit --no-verify`，
  那会连其它 hook 一起绕掉）。

退出码：0 = 所有「门」通过；1 = 有门失败；2 = 自身环境异常（如 git 不在 PATH）。
"""
import os
import re
import subprocess
import sys
import tempfile

# ── 输出编码兜底（沿用 2026-09-20 第十五轮 gs_gap_reconcile.py 的先例）──────────
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PY = sys.executable or "python"
LEDGER_REL = "S21-GameServer/docs/gs_coverage_ledger.tsv"

# 子进程统一用 UTF-8：本工具要**解析**子工具的 stdout 里的中文标记，
# 若让子进程按 GBK 输出，装饰字形会退化成 '?' 而中文仍在 —— 用 UTF-8 两头都稳。
CHILD_ENV = dict(os.environ, PYTHONIOENCODING="utf-8")

GATES = [
    {
        "key": "G1", "name": "规模账",
        "script": "S21-GameServer/tools/gs_size_census.py",
        "kind": "gate", "note": "六组闭合 + §二 逐文件行 + §二标题/六组小计/台架合计",
    },
    {
        "key": "G2", "name": "零引用 + §六 承载行",
        "script": "S21-GameServer/tools/gs_zeroref_census.py",
        "kind": "gate", "note": "数值仍是面（不判），§六 写的数 == 直出是门",
    },
    {
        "key": "G3", "name": "文档索引登记差集",
        "script": "文档/tools/doc_index_diff.py",
        "kind": "gate", "note": "md 逐份已登记 + §一·五 承载行 == 直出 + 表格不得断行 + 不得含非法控制字节",
    },
    {
        "key": "G4", "name": "覆盖对账",
        "script": "S21-GameServer/tools/gs_gap_reconcile.py",
        "kind": "gate", "note": "主档 + overlay 证据/用例校验",
    },
    {
        "key": "G6", "name": "根 README .cs 承载行",
        "script": "文档/tools/carrier_sync.py",
        "kind": "gate", "note": "四分项 + 总数 + 成员级闭合等式 == git 直出",
    },
    {
        "key": "G7", "name": "文档断言存在性",
        "script": "S21-GameServer/tools/gs_doc_claim_gate.py",
        "kind": "gate", "note": "§四/§七/§十 的「仍开缺陷」与「已落地修复」必须真在代码里（主档 = docs/gs_doc_claims.tsv）",
    },
    {
        "key": "G8", "name": "函数登记表新鲜度",
        "script": "S21-GameServer/tools/gs_func_index.py --check",
        "kind": "gate", "note": "docs/gs_function_registry.tsv 的**自动列**（addr/lib/pseudo/lua_name/src_refs/docs）"
                                "必须与直出一致；人工列 semantic/evidence/notes 不比。漂了就 `--build`",
    },
    {
        "key": "G9", "name": "采集账域口径",
        "script": "S21-GameServer/tools/gs_domain_audit.py",
        "kind": "gate", "note": "wire→内码 列值 == Normalize + 语义列 == 台账 + orig_has_case == 内码 ∈ 136 case 集",
    },
    {
        "key": "G10", "name": "跟踪口径闭合",
        "script": "S21-GameServer/tools/gs_track_parity.py",
        "kind": "gate", "note": "各服务目录：磁盘 .cs 集合 == git ls-files 集合（G1 的口径含未跟踪、G6 的口径只认已跟踪 "
                                 "⇒ 两把尺子差的那一格此前无人比；大小写改名按 case-twin 单列）",
    },
    {
        "key": "G11", "name": "主档 handler 自洽",
        "script": "S21-GameServer/tools/gs_handler_sanity.py",
        "kind": "gate", "note": "★ 2026-10-18 九码定性刀新增（**治「日志器当 handler」**）："
                                 "主档 handler 列三条判据 —— S1 fan-in ≥100（真 handler 实测 max 15，日志器 3,259）· "
                                 "S2 同一 handler 被 ≥3 码共用 · S3 台阶与 handler 自洽。"
                                 "病根：主档规则「case 后第一个 sub_ 即 handler」在 case 体以日志开头时必然误判 "
                                 "（sub_1404B48B0 曾被子虚乌有地记成 9 码的 handler）",
    },
    {
        "key": "G12", "name": "协议单元账新鲜度",
        "script": "S21-GameServer/tools/gs_unit_ledger.py --check",
        "kind": "gate", "note": "★ 2026-10-18 刀3 新增（**治「一个码盖住多个子协议」**）："
                                 "`docs/gs_unit_ledger.tsv` 一行 = 一个 (code, sub)，分母 136 → 427 "
                                 "（单码 107 + 子码 320）。本门只判「账 == 直出」，不判覆盖率高不高。"
                                 "⚠ 原注「U-L3+ 全 0 是实情」自刀7 起即已失效（刀7~11 逐轮抬档），"
                                 "2026-10-18 刀11 摘除 —— 现值一律现跑工具直出，不在门注里承载。"
                                 "★ 刀11 起阶梯含中间档 `U-L2f 部分帧取证`（只解出通用帧/只有帧头，"
                                 "**不计入 U-L3+**）；短码经 STAGE_IDX 查表，**不许拿数字当下标**"
                                 "（插档后 `U-L3` 的下标不再是 3，写死会全体静默错档）",
    },
    {
        "key": "G13", "name": "台账↔主档 handler",
        "script": "S21-GameServer/tools/gs_ledger_integrity.py --g13",
        "kind": "gate", "note": "★ 2026-10-18 刀4 新增（**治「同一事实两处承载」**）："
                                 "逐码比台账 handler 与主档 handler，码集不一致也判红。"
                                 "病根：台账曾按「case 体第一个 sub_」自己算一遍，9 个码写成日志器，"
                                 "而主档早已改正 —— 两处都在，谁也没错，只是不一致",
    },
    {
        "key": "G14", "name": "名字出处",
        "script": "S21-GameServer/tools/gs_ledger_integrity.py --g14",
        "kind": "gate", "note": "★ 2026-10-18 刀4 新增：① 有名字必须有 `name_src` 等级 ② 分级表覆盖全 136 码 "
                                 "③ 分级表名字与台账逐码相等。`D-不可查` **不判红**（已知无出处的登记），"
                                 "只统计打印 —— 判红就成了逼人删记录",
    },
    {
        "key": "G15", "name": "台账列序基线",
        "script": "S21-GameServer/tools/gs_ledger_integrity.py --g15",
        "kind": "gate", "note": "★ 2026-10-18 刀4 新增（**治「插列静默错列」**）：表头必须逐列等于 "
                                 "`gs_ledger_integrity.py:BASELINE`，新增列只能追加到末尾，且每行列数自洽。"
                                 "病根：刀2 把 `name_src` 插在索引 3，按下标取列的 `_r132_aggregate.py` "
                                 "把采集账 `our_stage` 写成 handler 地址，G9 一次报 12 条",
    },
    {
        "key": "G16", "name": "U-T2 判据",
        "script": "S21-GameServer/tools/gs_ut2_gate.py",
        "kind": "gate", "note": "★ 2026-10-19 刀21 新增（**治「终态档被写软」**）：overlay 里每条 `U-T2` "
                                 "必须同时满足 ① handler 体内零发送调用 ② 直接图 ≤6 跳不通发送器 "
                                 "③ 子树无「可能到达发送器的」间接调用（零站点，或全落在 PE **导入地址表**内）。"
                                 "病根：`gs_unit_ledger.py` **只信 overlay** —— 谁写一行 U-T2 就记一条终态，"
                                 "没有任何机检。IAT 口径走 PE 导入表（IDT）精确解析，缺 dump/ 时退化为段级近似并在输出里标明",
    },
    {
        "key": "G17", "name": "现况单页",
        "script": "文档/tools/status_page_gate.py",
        "kind": "gate", "note": "★ 2026-10-24 文档整理刀 步⑤ 新增（**治「现况承载点自己腐烂」**）："
                                 "主档 = `文档/现在做到哪.md`（全仓「现在做到哪」的唯一承载点）。四条判据："
                                 "**S1** §一 不得出现硬编码计数（该节规矩 = 只给现跑命令、不写死数字；"
                                 "白名单 = 版本号/门号区间/阶梯标签/期望值）· "
                                 "**S2** §二 每个 `日期 (提交区间)` 主键的 sha 必须真在 git 里、"
                                 "且日期 == 区间末提交的 author date · "
                                 "**S3** §四「仍未接线」表 == 代码地图 §二 标记抽取直出（逐行逐列 + 正文那句「共 N 行、其中 M 行命中」）· "
                                 "**S4** §五 的标题级撞号登记 == 全仓复算直出（**双向**：漏登与陈账都红）"
                                 "且去重数相等。★ S4 是四判据里最要紧的 —— 它让「新增一套编号而不登记」变成门红，"
                                 "「第九十八轮」那种真撞号此后编不出来。"
                                 "立门依据 = 本仓已实证三次「承载了就必漂，除非有门读它」"
                                 "（README 行数漂三次 · GS 总账文首指针腐烂 48 轮 · 文档索引承载行十五轮没跑过门）",
    },
    {
        "key": "G18", "name": "Markdown 表格列数",
        "script": "S21-GameServer/tools/gs_md_table_gate.py",
        "kind": "gate", "note": "★ 2026-10-30 数据消费轮新增（**治「G1~G17 全在读字节数，没一道读表格结构」**）："
                                 "三份主文档（GS 缺口总账 / 协议与取证手册 / 代码地图）里每张表的"
                                 "**每个数据行的未转义竖线数必须等于该表表头** ⇒ 少一个 = 丢了行尾"
                                 "（那一行会被并进下一行，验收口径整个看不见），多一个 = 生出空单元/串列。"
                                 "立门依据 = 本轮自己连着犯这两类错各一次，而 22 项台架与全部门全是绿的 "
                                 "⇒ 台账是唯一不会被编译和台架发现的产物，只能有门读它的结构。"
                                 "旧轮留下的 6 行进**基线豁免**（按文件名记账，改了形状就重新判红）。",
    },
]

# G4 的额外判据：这些句子出现即失败（工具本身只打 ⚠ 不置非零）。
G4_FORBIDDEN = [
    "overlay 里有证据文档不存在的行",
    "overlay 声明的集成用例",
]
G4_REQUIRED = "GS-GAP-RECONCILE OK"

ZERO_REF_RE = re.compile(r"零引用.*?：\*{0,2}(\d+)\s*项")
# G1 的 §二 比对：成功走这一句，失败则把「表写/直出/差」那几行原样带出来给人看。
DOC_OK_RE = re.compile(r"§二 全部 (\d+) 行")
DOC_BAD_RE = re.compile(r"(§二 的「行」列与磁盘直出不符|却没有这一行|但 `src/` 下没有这个文件|读不到 §二)")
# ★ G8（第一百一十五轮）：函数登记表新鲜度
G8_OK_RE = re.compile(r"(\d+) 行自动列与直出一致")
# ★ G9（2026-10-17 刀 0）：采集账域口径
G9_SUM_RE = re.compile(r"汇总：(\d+) 条判据失败 / (\d+) 项进优先队列")
# ★ G10（2026-10-17 UDP 心跳刀）：跟踪口径闭合
G10_OK_RE = re.compile(r"TRACK-PARITY OK —— (\d+) 个目录逐个闭合（跟踪 (\d+) = 磁盘 (\d+)）")


def run(cmd):
    """跑子进程，cwd 固定仓库根（与文档里的调用姿势一致）。"""
    return subprocess.run(
        cmd, cwd=ROOT, capture_output=True, text=True,
        encoding="utf-8", errors="replace", env=CHILD_ENV,
    )


def run_gate(g):
    # ★ 2026-09-27 第一百一十五轮：script 允许带参数（G8 = `gs_func_index.py --check`）⇒ 按空白拆开
    r = run([PY] + g["script"].split())
    detail = ""
    ok = r.returncode == 0
    out = (r.stdout or "") + (r.stderr or "")
    notes = []

    # ★★★ 第一百三十轮：门脚本崩了 ≠ 判据判红。原代码把「非零退出」一律读成「漂移」
    #   ⇒ 一个 locale 依赖的崩溃（`gs_func_index.py` 未给 `text=True` 指定 encoding）
    #   让 G8 在**登记表根本没漂**的树上长期报「★ 登记表自动列漂移」，
    #   而修复动作（`--build`）同样崩 ⇒ 看起来像「门坏了」，其实是「门的支架坏了」。
    #   现单独成一档：崩溃时明写崩溃，并把 traceback 尾巴抬出来。
    if "Traceback (most recent call last" in out:
        ok = False
        detail = "★ 门脚本崩溃（判据未跑完 ⇒ 既不是通过也不是漂移）"
        notes = [l.strip()[:160] for l in out.splitlines() if l.strip()][-4:]
        return ok, detail, r, notes

    if g["key"] == "G2":
        m = ZERO_REF_RE.search(r.stdout or "")
        detail = ("现值 %s 项" % m.group(1)) if m else "（未取到现值）"
        # ★ 2026-09-22 梳理轮：此处原来**无条件 `ok = True`**（注释写「面：退出码不参与判定」），
        #   那等于把工具后来加上的**承载行门**整个吃掉 —— 账实不符也会显示成通过。
        #   现改为**尊重退出码**。这不违背「面不是门」：该工具的退出码已精确化 ——
        #   ① 「有多少项」永不判失败（无可辩护阈值，第三十一轮的原话仍然算数）；
        #   ② 只有「代码地图 §六 写的数 ≠ 工具直出」才置非零（相等/不等就是有可辩护判据）。
        #   ⇒ 界线从「G2 一律不判」收窄成「**不判数值、只判账实**」。
        if ok:
            detail += "（数值仍是**面**，由人判）"
        else:
            detail = "★ **承载行漂移**（数值本身仍不判）：" + detail
        notes = [l.strip() for l in (r.stdout or "").splitlines() if "⛔" in l]

    if g["key"] == "G1":
        m = DOC_OK_RE.search(out)
        if ok and m:
            detail = "六组闭合 + §二 %s 行与磁盘逐行相等" % m.group(1)
        elif ok:
            # ★ 分组闭合却没印 §二 比对结果 —— 只可能是被 --no-doc-check 跳过，出声而不静默放过
            detail = "六组闭合（⚠ 未印 §二 比对结果 ⇒ 疑被 --no-doc-check 跳过）"
        notes = [l.strip() for l in (r.stdout or "").splitlines() if DOC_BAD_RE.search(l)]

    if g["key"] == "G8":
        m = G8_OK_RE.search(r.stdout or "")
        if ok and m:
            detail = "%s 行自动列与直出一致" % m.group(1)
        elif not ok:
            detail = "★ 登记表自动列漂移"
            notes = [l.strip() for l in (r.stdout or "").splitlines()
                     if l.strip().startswith(("0x", "表里有", "新增未登记"))]

    if g["key"] == "G9":
        m = G9_SUM_RE.search(r.stdout or "")
        if m:
            detail = "%s 条判据失败 · %s 项进优先队列" % (m.group(1), m.group(2))
        elif ok:
            detail = "（未取到汇总行）"
        notes = [l.strip() for l in (r.stdout or "").splitlines() if l.strip().startswith("⛔")]

    if g["key"] == "G10":
        m = G10_OK_RE.search(r.stdout or "")
        detail = ("%s 个目录逐个闭合（跟踪 %s = 磁盘 %s）" % m.groups()) if (ok and m) else "★ **跟踪口径有差额**"
        notes = [l.strip() for l in (r.stdout or "").splitlines()
                 if l.strip().startswith("⛔") or l.strip().startswith(("S2", "Common/"))]

    if g["key"] == "G4":
        bad = [s for s in G4_FORBIDDEN if s in out]
        if G4_REQUIRED not in out:
            ok = False
            detail = "未打印 %s" % G4_REQUIRED
        elif bad:
            ok = False
            detail = "虚报覆盖：%s" % " / ".join(bad)
        else:
            detail = "主档 + overlay 校验通过"

    if not ok and not detail:
        detail = "退出码 %d" % r.returncode
    if ok and not detail:
        detail = "通过"

    return ok, detail, r, notes


def ledger_check():
    """G5：把台账重生成到临时文件，与仓内台账逐行比对（不写工作树）。"""
    ledger = os.path.join(ROOT, LEDGER_REL)
    if not os.path.exists(ledger):
        return False, "台账不存在：%s" % LEDGER_REL, []

    fd, tmp = tempfile.mkstemp(suffix=".tsv")
    os.close(fd)
    try:
        r = run([PY, "S21-GameServer/tools/gs_gap_reconcile.py", "--tsv", tmp])
        if r.returncode != 0:
            return False, "重生成失败（退出码 %d）" % r.returncode, []
        with open(tmp, encoding="utf-8", errors="replace") as fh:
            fresh = fh.read().splitlines()
        with open(ledger, encoding="utf-8", errors="replace") as fh:
            repo = fh.read().splitlines()
    finally:
        try:
            os.remove(tmp)
        except OSError:
            pass

    if fresh == repo:
        return True, "%d 行逐行一致" % len(repo), []

    import difflib
    diff = [l for l in difflib.unified_diff(repo, fresh, "仓内台账", "工具直出", lineterm="", n=0)
            if l[:1] in "+-" and l[:3] not in ("+++", "---")]
    return False, "落后：%d 行与工具直出不符" % len(diff), diff


def install_hook():
    """把本门装进 .git/hooks/pre-commit（与既有 Qoder post-commit/post-checkout 并存）。"""
    hooks = os.path.join(ROOT, ".git", "hooks")
    if not os.path.isdir(hooks):
        print("不是 git 仓库或缺 .git/hooks：%s" % hooks, file=sys.stderr)
        return 2
    target = os.path.join(hooks, "pre-commit")
    begin, end = "# BEGIN workbuddy-preflight-gate", "# END workbuddy-preflight-gate"
    body = (
        "#!/bin/sh\n"
        "%s\n"
        "# 由 S21-GameServer/tools/preflight.py --install-hook 写入。\n"
        "# 重跑安装即覆盖本段；本段之外的既有内容会原样保留。\n"
        '"%s" "%s" --quiet || exit 1\n'
        "%s\n"
    ) % (begin, PY, os.path.join(ROOT, "S21-GameServer", "tools", "preflight.py"), end)

    if os.path.exists(target):
        old = open(target, encoding="utf-8", errors="replace").read()
        if begin in old:
            head, rest = old.split(begin, 1)
            _, tail = rest.split(end, 1)
            # ★ body 自带 shebang，而 head 里还留着上一次安装写的那行 ⇒ **每重装一次多一行
            #   `#!/bin/sh`**（2026-10-13 实测已累积到 2 行；起因是仓库从 D: 迁到 E:、
            #   为修 hook 里的旧盘符而重跑安装）。第 2 行起 `#!` 只是注释 ⇒ 无害，但会一直长，
            #   且让「标记段之外的既有内容原样保留」这句自称变成假话 ⇒ 就地吃掉紧邻的 shebang 行。
            head = re.sub(r'\A(?:[ \t]*#!.*\n)+', "", head)
            new = head + body + tail.lstrip("\n")
        else:
            new = body + "\n" + old
    else:
        new = body

    with open(target, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(new)
    try:
        os.chmod(target, 0o755)
    except OSError:
        pass
    print("已安装：%s" % os.path.relpath(target, ROOT))
    print("  逃生口：PREFLIGHT_SKIP=1 git commit ...（不要用 --no-verify，那会绕掉全部 hook）")
    return 0


def main():
    if "--list" in sys.argv:
        for g in GATES:
            print("%s  %-18s %-46s %s" % (g["key"], g["name"], g["script"], g["note"]))
        print("G5  %-18s %-46s %s" % ("台账新鲜度", "tools/gs_gap_reconcile.py --tsv <tmp>",
                                      "直出与仓内台账逐行一致"))
        return 0

    if "--install-hook" in sys.argv:
        return install_hook()

    quiet = "--quiet" in sys.argv

    if os.environ.get("PREFLIGHT_SKIP") == "1":
        print("PREFLIGHT 已按 PREFLIGHT_SKIP=1 整门放行（应急逃生口）")
        return 0

    results = []
    for g in GATES:
        ok, detail, _, notes = run_gate(g)
        results.append((g["key"], g["name"], g["kind"], ok, detail, notes))

    ok5, detail5, diff5 = ledger_check()
    results.append(("G5", "台账新鲜度", "gate", ok5, detail5, []))

    if not quiet:
        _max_key = max(int(g["key"][1:]) for g in GATES)
        print("GS 提交前检查门 —— %d 道门（G1~G%d；★ 本行原写死「四道门 + 台账新鲜度」，"
              "自 G5/G6/G7/G8 陆续加入后一直是陈账，第七十七轮改为按 GATES 现算，"
              "2026-10-17 刀 0 起连门号也现算）" % (len(GATES) + 1, _max_key))
        print("  （G2 的**数值**仍是「面」，由人判；但它的**承载行**（代码地图 §六 写的数 == 直出）"
              "是门，`kind` 早已是 gate —— 本行原文写「不参与判定」与 :104 自相矛盾，2026-10-17 订正）")
        print()
        for key, name, kind, ok, detail, _ in results:
            mark = "OK  " if ok else "FAIL"
            tag = "门" if kind == "gate" else "面"
            print("  [%s] %s %-18s [%s] %s" % (mark, key, name, tag, detail))
        for key, name, kind, ok, detail, notes in results:
            if ok or not notes:
                continue
            print()
            print("  %s（%s）失败明细（前 12 行）：" % (key, name))
            for line in notes[:12]:
                print("      %s" % line[:150])
        if diff5:
            print()
            print("  台账漂移明细（前 12 行；口径 = 重生成后逐行比对，不改工作树）：")
            for line in diff5[:12]:
                print("      %s" % line[:150])

    failed = [r for r in results if r[2] == "gate" and not r[3]]
    if failed:
        print()
        print("PREFLIGHT FAILED —— %d 道门未通过：%s"
              % (len(failed), " ".join(r[0] for r in failed)))
        print("  修法：跑对应工具看明细；台账漂移 ⇒ "
              "`python S21-GameServer/tools/gs_gap_reconcile.py --tsv docs/gs_coverage_ledger.tsv` 后一并提交。")
        return 1

    print()
    print("PREFLIGHT OK —— %d 道门全过%s"
          % (len([r for r in results if r[2] == "gate"]), "" if not quiet else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
