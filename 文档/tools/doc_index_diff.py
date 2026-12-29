#!/usr/bin/env python3
"""文档索引登记差集 —— 给「全仓 md 是否逐份登记在索引里」装一道**机器门**。

为什么有这个工具（代码地图 §八-22 / §十 的挂账）：

  代码地图 §八-22 那笔账（「索引是否逐份登记」）第二十五轮是靠**一次性集合比对**结的：
  把 46 份范围内每一份的路径与 `文档/README.md` 全文出现过的 `.md` 引用做差集，
  得「44 份有承载、2 份缺」并补进表。
  ⇒ 但那是一次性的 —— **本文没有机器门，新增档仍会漏**。本脚本就是那道门。

口径（与 §八-22 结案时留档的复算脚本逐条一致，**第三十四轮补一处盲区**）：

  范围 = `git ls-files '*.md'` **∪ `git ls-files --others --exclude-standard '*.md'`**
         → 剔除 `reference/`（只读登记卷）
         → 再剔除 `.ida-mcp/`（取证底稿，不进索引表）
  判据（★★ 2026-11-05 卫生轮改严，见下「判据 v6」）= 范围内每一份须在 `文档/README.md` 的
         **表行 / 墓碑行**里有**结构化登记**，正文裸名提及不再算数。

★ **判据 v6（2026-11-05 卫生轮）**：原判据是「basename 在**全文任意位置**出现过」。
  实测它有两个方向的错，且都被量过：
    ① **假绿（漏报）** —— 只要在正文里提一嘴文件名，门就绿。本仓自己踩过：把 5 份漏登档
       按文件名写进一条 ★ 叙述后，门立刻从「漏登 5」翻成「漏登 0」（`文档/README.md` §一·五
       上方的登记已成历史注记）。
    ② **同名冒充（更硬）** —— basename 相同即可互相顶替。实测 scope 里有 4 种重名
       （`README.md` / `run-notes.md` / `00-总览与方法.md` / `B-multiseason.md`），
       其中 3 份 `run-notes.md` 只因表里写过一次就**全绿**。
  ⇒ 现口径（证据**必须来自表行**，三选一）：
      ① **目录级**：p 的某一级目录以 `dir/` 形式出现在表行里，且该目录真实存在
         —— 承认「索引以册/目录为登记粒度」这一既有实践（CS 的子目录底稿由 CS 唯一现状册承载）；
      ② **文件级**：basename 在 scope 内**唯一**，且该 basename 出现在表行里；
      ③ **路径级**：表行里的引用经规范化（相对 `文档/` 或相对仓库根**双基准**）后 == p
         —— 这条专治 `README.md` 这类目录入口文档，同名的多份必须各自给出可解析路径。
  ⚠ **收紧代价是已知的**：改用本口径当场翻出 47 份「表里没有结构化登记」的档（2026-11-05 实测），
    其中 26 份是 CS 三个子目录的底稿（由目录级行一次收口）、其余按文件/路径逐条补。
    ⇒ **改判据的同一刀必须把索引补齐**，否则门红就是自己造的。

  ★ **第三十四轮补的盲区**（实测踩到）：原口径只有 `git ls-files`（**已跟踪**）⇒
    **一份刚写出来、还没 `git add` 的新档会被整门漏过** —— 而「新写一份取证档」恰恰是最容易
    忘记登记索引的时刻。实测：新增 `宿主API缺口取证_2026-09-21.md` 后本门仍报「漏登 0」。
    ⇒ 现把 `--others --exclude-standard`（未跟踪但**未被 .gitignore 忽略**）并进来。
  ★ **只并「未忽略」的**：`S21/`、`S20/` 两个上一代工作区是被 `.gitignore` 忽略的，
      不属于本仓文档面（见索引 §一·五(5) 表末的说明）。
  ★★ **2026-10-27 补的第三条范围护栏 —— 剔除 `build/` 下的全树副本**：
    取证/验收用的临时克隆若铺在 `build/` 下，会把整棵文档树复制进来（实测一次 +188 份、
    另一次 +23 份），而本门范围是 `git ls-files ∪ --others --exclude-standard` 且
    `build/` 未被 gitignore ⇒ 份数被 scratch 副本打飞。判据：**某目录下存在 `文档/README.md`
    即视为全树副本根**，该根下的所有 md 一律不计入门内。真正的 `build/` 过程底稿
    （无 `文档/README.md`）仍照常计入。
    ★ **2026-11-05 卫生轮订正**：原文写「`build/` 未被 gitignore」—— 现实测 **`build/` 已在
      `.gitignore:169` 被忽略**（`.wt/`=:110 · `.qoder/`=:112 · `S21/`=:60 · `S20/`=:59 ·
      `dump/`=:14 · `ida_db/`=:23 · `_功能面对照/`=:148 · `_伪码索引/`=:150 ·
      `_三季逐函数对比/`=:151 同批被忽略）。⇒ 该护栏**不是多余**：① `git ls-files` 里仍可能有
      **历史上被跟踪过**的副本件（当前实测 = 0 份，但判据不能依赖这一点）；② 副本若被放在
      `build/` 之外（整树克隆到 `_tmp_clone/` 之类），本护栏照样生效 —— 它按「含
      `文档/README.md`」识别副本根，**不按路径前缀识别**。

  ★★ **2026-09-22 梳理轮补的第二条判据 —— 承载行的份数必须 == 本工具直出**：
    原判据只管「basename 在索引正文出现过」⇒ **登得上、数不对**这一类**全绿放过**。实测踩到：
    索引 §一·五 ★ 承载行停在第四十六轮的 `70/60/50`，而本工具现出 `76/66/56`，**G3 照报通过**
    —— 一份数落后 **15 轮 / 6 份**而门是绿的。这与 GS 第四十三轮「G1 开始逐行去读 §二」同因同治，
    本判据就是那条规矩在文档侧的版本。
    判据：取索引全文中**最后一条**匹配 `全仓 N / 剔 `reference/` M / 再剔 `.ida-mcp/` K` 的行
    （★ 按轮次追加 ⇒ **最后一条 = 现值承载点**，这是该节的既有写法约定），
    三元组须逐位等于本工具直出的 `全仓 / 剔 reference/ / 再剔 .ida-mcp/`。
    ⚠ **读不到承载行同样判失败、不走「跳过即通过」** —— 一扇门在读不到依据时返回成功就等于没门
      （沿 GS 代码地图 §九 对 G1 的同一规矩）。

用法：
  python 文档/tools/doc_index_diff.py
  python 文档/tools/doc_index_diff.py --json out.json
退出码：**四条判据全过**才 0 ——
  ① 范围内 md **逐份已有表行登记**（judged by 判据 v6：目录级 / 唯一 basename 的文件级 /
     双基准可解析的路径级，三选一；正文裸名提及**不算**）；
  ② §一·五 **承载行三元组 == 本工具直出**（读不到承载行亦判失败）；
  ③ ★ 2026-09-22 梳理轮新增：**入库 md 的 markdown 表格行不得断行**
     （以竖线开头却不以竖线结尾；跳过围栏代码块；先剥行尾 CR）。
  ④ ★ 2026-09-22 梳理轮新增：**入库 md 不得含非法控制字节**
     （NUL/BEL/BS/VT/FF/x1C-1F/DEL —— ⚠ **CR 与 TAB 除外，本仓两者均合法**，见该判据段注释）。
  任一不符 ⇒ 1。
"""
import json
import os
import re
import subprocess
import sys
from urllib.parse import unquote

# ── 输出编码兜底（沿用 gs_gap_reconcile.py 第十五轮先例）──────────────────────
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
INDEX_REL = "文档/README.md"

EXCLUDE_PREFIXES = ("reference/", ".ida-mcp/")

# ── 判据 v6 的三类证据（2026-11-05 卫生轮）──────────────────────────────────
# 表行 = strip 后以 "|" 开头且以 "|" 结尾；墓碑行 = 含 "~~" 且含 ".md"（本仓退役档的写法）。
ROW_START = re.compile(r"^\s*\|")
MD_TOKEN = re.compile(r"([^)\]()<>`\s]+\.md)")
MD_LINK = re.compile(r"\]\(([^)\s]+?\.md)(?:#[^)]*)?\)")
MD_TICK = re.compile(r"`([^`\s]+?\.md)`")
# 目录前缀：至少一段、以 "/" 结尾；字符集刻意不含 ":" 与空格，避免把 "http://" 之类抓进来。
DIR_TOKEN = re.compile(r"([A-Za-z0-9_.\-\u4e00-\u9fff]+(?:/[A-Za-z0-9_.\-\u4e00-\u9fff]+)*/)")


def table_rows(index_text):
    """索引里算「登记位」的行：表格行 + 墓碑行。

    ★ 只认这两类 —— 正文段落里提一嘴文件名**不再算登记**（这正是 v6 要堵的假绿）。
    """
    rows = []
    for line in index_text.split("\n"):
        s = line.rstrip("\r").strip()
        if ROW_START.match(s) and s.endswith("|"):
            rows.append(s)
        elif "~~" in s and ".md" in s:
            rows.append(s)
    return rows


def registration(index_text, scope):
    """返回 {path: (是否已登记, 证据类别, 说明)}；证据只取自表行/墓碑行。

    三类证据见文件头「判据 v6」。重复 basename 不许互相顶替（同名冒充是本轮实测的真缺陷）。
    """
    rows = table_rows(index_text)

    file_names = set()      # 表行里出现过的文件名
    dir_decl = {}           # 表行里声明过份数的目录前缀 → 声明值（须与实际份数相等才采信）
    linked = set()          # 表行里出现过的、规范化后的仓库相对路径
    for s in rows:
        for m in MD_TOKEN.finditer(s):
            file_names.add(os.path.basename(m.group(1).replace("\\", "/")))
        # ★ 目录级证据必须来自**显式目录写法 + 显式份数声明**。三条排除，缺一条就漏（全部实测踩过）：
        #   ① `../S21-X/docs/SomeFile.md` —— 链接一个文件不该顺带登记整棵父目录；
        #   ② `.tsv` / `.json` / `.xml` 等**非 md** 文件引用同样会把父目录登记掉
        #      （实测：`S21-GameServer/docs/gs_frame_sweep.tsv` 让整个 `S21-GameServer/docs/` 变成登记位）；
        #   ③ **一级目录**最危险 —— `S21-GameServer/` 若被当成登记位，该服 100+ 份档全部自动绿、
        #      新写的档根本不用进表（实测：新立的 `GS缺口优先级…md` 就是这样漏掉的）。
        #   ⇒ 判据 = 目录前缀后**紧跟「（N 份）」**才算登记位，且 N 必须等于该目录下 scope 内实际份数。
        #     份数即锁：目录增删文件 ⇒ 声明失效 ⇒ 门红，逼你回来改声明或补文件级行。
        for m in DIR_TOKEN.finditer(s):
            d = m.group(1).replace("\\", "/")
            tail = s[m.end():]
            if re.match(r"[^/\s]*\.\w+", tail):
                continue
            cm = re.match(r"[`\s]*[（(]\s*(\d+)\s*份", tail)
            if not cm:
                continue
            dir_decl[d] = int(cm.group(1))
        for t in [m.group(1) for m in MD_LINK.finditer(s)] + [m.group(1) for m in MD_TICK.finditer(s)]:
            if t.startswith(("http://", "https://")):
                continue
            t = t.replace("\\", "/")
            if t.startswith("./"):
                t = t[2:]
            # ★ 链接里的空格是 %20（含空格的目录如 `Test Bot/`），解码后再比对
            t = unquote(t)
            linked.add(os.path.normpath(os.path.join(INDEX_REL.rsplit("/", 1)[0], t)).replace("\\", "/"))
            linked.add(os.path.normpath(t).replace("\\", "/"))

    # ★ 目录前缀必须**真实存在**且**声明份数 == 该目录下 scope 内实际份数**才算。
    #   存在性一关挡 `0x24/` 这类正文片段；份数一关挡「用一条目录行顶掉整棵交付树」。
    actual = {}
    for p in scope:
        parts = p.split("/")[:-1]
        for i in range(1, len(parts) + 1):
            prefix = "/".join(parts[:i]) + "/"
            if prefix in dir_decl:
                actual[prefix] = actual.get(prefix, 0) + 1
    dir_prefixes = {d for d in dir_decl
                    if os.path.isdir(os.path.join(ROOT, d.rstrip("/")))
                    and actual.get(d, 0) == dir_decl[d]}
    dir_mismatch = {d: (dir_decl[d], actual.get(d, 0))
                    for d in dir_decl if actual.get(d, 0) != dir_decl[d]}

    heap = {}
    for p in scope:
        heap[os.path.basename(p)] = heap.get(os.path.basename(p), 0) + 1
    dup = {b for b, n in heap.items() if n > 1}

    out = {}
    for p in scope:
        parts = p.split("/")[:-1]
        for i in range(1, len(parts) + 1):
            if "/".join(parts[:i]) + "/" in dir_prefixes:
                out[p] = (True, "目录级", "/".join(parts[:i]) + "/")
                break
        else:
            base = os.path.basename(p)
            if base in file_names and base not in dup:
                out[p] = (True, "文件级", base)
            elif p in linked:
                out[p] = (True, "路径级", p)
            elif base in dup:
                out[p] = (False, "同名未消歧", base)
            else:
                out[p] = (False, "无表行", "-")
    return out, {"rows": len(rows), "file_names": len(file_names),
                 "dir_prefixes": len(dir_prefixes), "linked": len(linked),
                 "dup": sorted(dup), "dir_mismatch": dir_mismatch}


# ★★ 承载行判据（2026-09-22 梳理轮新增）：索引 §一·五 里那份「全仓 md 份数唯一承载点」的格式。
#    该节按轮次**追加** ★ 条目 ⇒ **最后一条即现值承载点**（本节既有写法约定）。
CARRIER_RE = re.compile(
    r"全仓\s*(\d+)\s*/\s*剔\s*`?reference/?`?\s*(\d+)\s*/\s*再剔\s*`?\.ida-mcp/?`?\s*(\d+)"
)


def find_carrier(index_text):
    """返回 (行号, (全仓, 剔reference, 再剔ida-mcp))；一条都没有则返回 None。"""
    last = None
    for lineno, line in enumerate(index_text.splitlines(), 1):
        m = CARRIER_RE.search(line)
        if m:
            last = (lineno, tuple(int(g) for g in m.groups()))
    return last


# ── 第三条判据（2026-09-22 梳理轮）：markdown 表格行**不得断行** ──────────────────────
# 为什么加：本轮写文档时连犯三次同一个错 —— 往表格单元格里插换行，导致该行以竖线开头却不以
# 竖线结尾 ⇒ **整张表渲染断裂**；而当时已有的两条判据（登记差集 + 承载行数）**全绿**，
# 没有一条看得见这件事，三处全靠人工 grep 才抓到。
# ⚠ 上线时顺带抓到两处**同类既有缺陷**（均非本轮引入，已当场修完）：
#   · `代码地图:867-868` 第二十九轮处置表某行溢出到次行 ⇒ 并回一行；
#   · `Lua桥接层规格:2314` 一行被截成两行（「含 **bool** 穷举」的 "b" 落在换行处）⇒ 字节级复原。
#   ⇒ 所以本判据上线基线是 **0，不是"有一处已知豁免"** —— **不设白名单**，缺陷当场修完。
#
# ★★ 两条实现坑，都是实测踩到的，别改回去：
#   ① 必须按 "\\n" 切行，**不能用 str.splitlines()** —— 后者还会在 VT/FF/ NEL 等处断行，
#      会把正常行误判成断行（本轮排查时就被它误导过一次，以为文件里有控制字符）。
#   ② 必须先剥行尾的 CR —— 本仓 `.gitattributes` 走行尾跟随 autocrlf，工作树里
#      `*.md`/`*.cs` **混用 LF 与 CRLF**（实测 316 个 .cs 里 54 个是 CRLF），
#      不剥 CR 则**每一个 CRLF 文件的所有表格行都会假红**。
#      ⇒ ⚠ 由此得一条推广：**任何"扫字符"的判据都不能拿控制字符当缺陷信号**，
#        CR 在本仓是正常状态；第一轮探索就是踩了这个坑（扫出 10,213 处"污染"，全是 CR）。
FENCE_RE = re.compile(r"^\s*(?:```|~~~)")
ROW_RE = re.compile(r"^\s*\|")


def broken_table_rows(rel_paths):
    """返回 [(相对路径, 行号, 行首 60 字)]：以竖线开头却不以竖线结尾的表格行。

    ★ 跳过围栏代码块内的行（里面的竖线是正文不是表格）；★ 先剥行尾 CR。
    """
    bad = []
    for rel in rel_paths:
        p = os.path.join(ROOT, rel)
        if not os.path.exists(p):
            continue
        with open(p, "rb") as fh:
            text = fh.read().decode("utf-8", errors="replace")
        in_fence = False
        for n, line in enumerate(text.split("\n"), 1):      # ← 不是 splitlines()
            s = line.rstrip("\r")                            # ← 剥 CR
            if FENCE_RE.match(s):
                in_fence = not in_fence
                continue
            if in_fence:
                continue
            if ROW_RE.match(s) and not s.rstrip().endswith("|"):
                bad.append((rel, n, s.strip()[:60]))
    return bad


# ── 第四条判据（2026-09-22 梳理轮）：入库 md 不得含**非法控制字节** ────────────────────
# 起因：第三条判据上线时，为定位一处"断行"而做字节级扫描，意外查出
# `Lua桥接层规格_2026-09-19.md`（索引 §一·五(1) 列为**现行权威**）含 **11 处转义序列污染**：
# 6×NUL / 2×BS / 2×VT / 1×FF，**每一处吃掉一个字母或数字** ——
#   `\0xFFFF`→NUL+"xFFFF" · `\byte_…`→BS+"yte_…" · `\v1..v4`→VT+"1..v4" · `\False`→FF+"alse"
# ⇒ 病因是某次写入把文本里的 `\0` `\b` `\v` `\f` **当转义序列解释了一遍**，不是随机损坏。
# ★ 还原映射因此**唯一**：NUL→'0' · BS→'b' · VT→'v' · FF→'F'（本轮已按此 1:1 等长复原 11 处）。
# ★★ 且**被他证独立佐证**（不是自洽即算数）：`GameObjectPartyTable.cs:15` 里有逐字的
#    `byte_146DA3375[140 * obj.PartyNumber]`，`buffSendValue` 另在 3 份文件出现 ⇒ 补的字正确。
#
# ⚠⚠ **字节集合的排除名单是踩出来的，两处都不能省**：
#   · **CR(0x0D) 合法** —— 本仓 `.gitattributes` 走行尾跟随 `core.autocrlf`，工作树混用 LF/CRLF
#     （实测 316 个 `.cs` 里 **54 个** 是 CRLF）⇒ 一并判则扫出 **10,213 处**"污染"，门一上线即废；
#   · **TAB(0x09) 合法** —— 入库 md 里 **4 份共 57 个** TAB 是正常制表（代码块/对齐用）；
#   ⇒ 朴素"扫控制字符"的三个直觉信号里 **CR 和 TAB 两个都是错的**，只有余下的才是真缺陷。
# ⇒ 所以这条判据**有可辩护阈值**（不同于"零引用有多少项"）：余下这些字节在 markdown 正文里
#   **没有任何合法用途**，出现即缺陷 ⇒ **零白名单**。本轮修完 11 处后，全仓入库 md 现值 **0**。
CTRL_ILLEGAL = frozenset([0, 7, 8] + list(range(11, 13)) + list(range(14, 32)) + [127])
CTRL_NAME = {0: "NUL", 7: "BEL", 8: "BS", 11: "VT", 12: "FF", 27: "ESC", 127: "DEL"}


def control_bytes(rel_paths):
    """返回 [(相对路径, 偏移, 字节值, 行号)]：出现非法控制字节的位置。"""
    hits = []
    for rel in rel_paths:
        p = os.path.join(ROOT, rel)
        if not os.path.exists(p):
            continue
        b = open(p, "rb").read()
        for off, ch in enumerate(b):
            if ch in CTRL_ILLEGAL:
                hits.append((rel, off, ch, b.count(10, 0, off) + 1))
    return hits


def _ls(args):
    out = subprocess.run(
        ["git", "ls-files"] + args,
        cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    return [p for p in out.stdout.split("\n") if p.strip()]


def all_md():
    """已跟踪 ∪ 未跟踪（未忽略）。

    ★ 第三十四轮：原先只取已跟踪 ⇒ **刚写出来还没 `git add` 的新档会被整门漏过**
      （实测：新增一份取证档后本门仍报「漏登 0」）。而「新写一份档」正是最容易忘登记的时刻。
    ★ 2026-10-27：新增 `strip_clone_copies` 范围护栏，剔除 build/ 下的全树副本。
    """
    tracked = _ls(["*.md"])
    untracked = _ls(["--others", "--exclude-standard", "*.md"])
    return tracked, untracked


def strip_clone_copies(paths):
    """剔除 build/ 下的全树副本：某目录含 `文档/README.md` 即视为副本根。

    返回 (过滤后的路径, 副本根列表)。真正的 build/ 过程底稿（无该标记）不受影响。
    """
    roots = set()
    for p in paths:
        q = p.replace("\\", "/")
        if q.startswith("build/") and q.endswith("/文档/README.md"):
            roots.add(q[: -len("/文档/README.md")] + "/")
    if not roots:
        return paths, []
    kept = [p for p in paths
            if not any(p.replace("\\", "/").startswith(root) for root in roots)]
    return kept, sorted(roots)


def main():
    tracked, untracked = all_md()
    tracked, tracked_roots = strip_clone_copies(tracked)
    untracked, untracked_roots = strip_clone_copies(untracked)
    clone_roots = sorted(set(tracked_roots) | set(untracked_roots))
    all_md_list = sorted(set(tracked) | set(untracked))
    no_ref = [p for p in all_md_list if not p.startswith("reference/")]
    scope = [p for p in no_ref if not p.startswith(".ida-mcp/")]

    index_path = os.path.join(ROOT, INDEX_REL)
    if not os.path.exists(index_path):
        print("⛔ 找不到索引文件 %s" % INDEX_REL)
        return 1
    index_text = open(index_path, encoding="utf-8", errors="replace").read()

    reg, reg_stats = registration(index_text, scope)
    missing = [p for p in scope if not reg[p][0]]
    by_kind = {}
    for p in scope:
        if reg[p][0]:
            by_kind[reg[p][1]] = by_kind.get(reg[p][1], 0) + 1

    print("文档索引登记差集（索引 = %s）" % INDEX_REL)
    print()
    if clone_roots:
        print("  ↳ 已剔除 build/ 全树副本根：%s" % "、".join(clone_roots))
    print("  全仓 md            = %3d   （已跟踪 %d ∪ 未跟踪未忽略 %d）"
          % (len(all_md_list), len(tracked), len(untracked)))
    if untracked:
        print("      ⚠ 其中**未跟踪**的（新写还没 git add 的档 —— 第三十四轮才并进本门）：")
        for p in sorted(untracked):
            print("          %s" % p)
    print("  剔 reference/      = %3d" % len(no_ref))
    print("  再剔 .ida-mcp/     = %3d   ← 本表应覆盖范围" % len(scope))
    print()
    print("  登记位（判据 v6：证据只取自表行/墓碑行）")
    print("      表行 %d 条 · 文件级名 %d · 目录级前缀 %d（须真实存在）· 路径级 %d"
          % (reg_stats["rows"], reg_stats["file_names"], reg_stats["dir_prefixes"], reg_stats["linked"]))
    print("      已登记按证据分档：目录级 %d · 文件级 %d · 路径级 %d"
          % (by_kind.get("目录级", 0), by_kind.get("文件级", 0), by_kind.get("路径级", 0)))
    if reg_stats["dup"]:
        print("      ⚠ 同名 %d 种（**不许互相顶替**，必须目录级或给出可解析路径）：%s"
              % (len(reg_stats["dup"]), "、".join(reg_stats["dup"])))
    print()
    print("★ 范围内**无表行登记**的：%d 份" % len(missing))
    if missing:
        for p in missing:
            print("    ⚠ [%s] %s" % (reg[p][1], p))
        print()
        print("  ⇒ 索引 §一·五 的份数账**不闭合** ⛔ —— 把上列各份补成表行再复跑。")
        print("     补法二选一：① 目录级行（一个目录一行，如 `| S21-X/docs/取证/ | …底稿 N 份，数字勿引用 |`）")
        print("                  ② 文件级/路径级行（权威册必须走这条，别靠目录级掩护）")
    else:
        print("  ⇒ 范围内 %d 份**逐份已有表行登记** ✓" % len(scope))

    # ── 第二条判据：承载行的三个份数必须 == 本工具直出（2026-09-22 梳理轮新增）──
    truth = (len(all_md_list), len(no_ref), len(scope))
    carrier = find_carrier(index_text)
    carrier_bad = False
    print()
    print("★ 承载行比对（§一·五 ★ 行 = 全仓 md 份数唯一承载点）")
    if carrier is None:
        carrier_bad = True
        print("    ⛔ 索引全文里**找不到承载行** —— 判失败，不走「跳过即通过」")
        print("       （读不到依据就返回成功 = 没门。GS 代码地图 §九 对 G1 同此规矩。）")
        print("       期望格式：全仓 N / 剔 `reference/` M / 再剔 `.ida-mcp/` K，现值应为 %d/%d/%d" % truth)
    else:
        cl, cv = carrier
        print("    承载行 :%d 直出 = %d / %d / %d      本工具 = %d / %d / %d"
              % (cl, cv[0], cv[1], cv[2], truth[0], truth[1], truth[2]))
        if cv == truth:
            print("    ⇒ 逐位相等 ✓")
        else:
            carrier_bad = True
            names = ("全仓", "剔 reference/", "再剔 .ida-mcp/")
            for i in range(3):
                if cv[i] != truth[i]:
                    print("    ⛔ %s：文中 %d  vs  实测 %d  （差 %+d）"
                          % (names[i], cv[i], truth[i], truth[i] - cv[i]))
            print("    ⇒ **承载行陈旧** —— 把索引 §一·五 末尾追加分位的 ★ 行改成上面三个数再复跑。")

    # ── 第三条判据：表格行不得断行（2026-09-22 梳理轮新增）──
    broken = broken_table_rows(scope)
    print()
    print("★ markdown 表格断行检查（范围内 %d 份；跳过围栏代码块；已剥行尾 CR）" % len(scope))
    if broken:
        for rel, n, frag in broken[:12]:
            print("    ⛔ %s:%d  %s" % (rel, n, frag.replace("|", "¦")))
        if len(broken) > 12:
            print("    …另 %d 处" % (len(broken) - 12))
        print("    ⇒ **表格行被折成多行 ⇒ 整表渲染断裂**。把该行并回一行（单元格内换行请用 "
              "`<br>`，或在文字里用句号断开），不要留裸换行。")
    else:
        print("    ✅ 范围内无断行表格 ✓")
    # ⚠ `.ida-mcp/` 底稿不在门内（本工具口径剔它），只报数让人看见 —— 面，不判失败。
    ida_broken = broken_table_rows([p for p in no_ref if p.startswith(".ida-mcp/")])
    print("    ℹ `.ida-mcp/` 底稿（剔在门外面，**不判失败**）：%d 份中 %d 处"
          % (len([p for p in no_ref if p.startswith(".ida-mcp/")]), len(ida_broken)))

    # ── 第四条判据：入库 md 不得含非法控制字节（2026-09-22 梳理轮新增）──
    ctrl = control_bytes(scope)
    print()
    print("★ 控制字节检查（范围内 %d 份；★ 排除 CR 与 TAB —— 本仓两者均合法）" % len(scope))
    if ctrl:
        for rel, off, ch, ln in ctrl[:12]:
            print("    ⛔ %s:%d (偏移 %d) 0x%02X %s"
                  % (rel, ln, off, ch, CTRL_NAME.get(ch, "")))
        if len(ctrl) > 12:
            print("    …另 %d 处" % (len(ctrl) - 12))
        print("    ⇒ 这是**转义序列污染**（`\\0`→NUL · `\\b`→BS · `\\v`→VT · `\\f`→FF，反斜杠连首字母一起吃掉）。")
        print("      还原映射唯一：NUL→'0' BS→'b' VT→'v' FF→'F'；逐处**必须**拿仓内其他出处他证再补。")
    else:
        print("    ✅ 范围内无非法控制字节 ✓")
    ctrl_ida = control_bytes([p for p in no_ref if p.startswith(".ida-mcp/")])
    print("    ℹ `.ida-mcp/` 底稿（剔在门外面，**不判失败**）：%d 处" % len(ctrl_ida))

    if "--json" in sys.argv:
        out = sys.argv[sys.argv.index("--json") + 1]
        with open(out, "w", encoding="utf-8") as fh:
            json.dump(
                {
                    "all_md": len(all_md_list),
                    "tracked": len(tracked),
                    "untracked": len(untracked),
                    "no_reference": len(no_ref),
                    "scope": len(scope),
                    "clone_roots": clone_roots,
                    "missing": missing,
                    "missing_reason": {p: reg[p][1] for p in missing},
                    "registered_by": {p: reg[p][1] for p in scope if reg[p][0]},
                    "registration_stats": reg_stats,
                    "carrier_line": carrier[0] if carrier else None,
                    "carrier": list(carrier[1]) if carrier else None,
                    "truth": list(truth),
                    "carrier_ok": not carrier_bad,
                    "broken_rows": ["%s:%d" % (r, n) for r, n, _ in broken],
                    "control_bytes": ["%s:%d:0x%02X" % (r, ln, c) for r, _o, c, ln in ctrl],
                },
                fh, ensure_ascii=False, indent=2,
            )
        print("  JSON 已写 %s" % out)

    failed = bool(missing) or carrier_bad or bool(broken) or bool(ctrl)
    if failed:
        print()
        print("DOC-INDEX-DIFF FAILED —— 漏登 %d 份 · 承载行 %s · 表格断行 %d 处 · 非法控制字节 %d 处"
              % (len(missing), "陈旧/缺失 ⛔" if carrier_bad else "OK", len(broken), len(ctrl)))
    else:
        print()
        print("DOC-INDEX-DIFF OK —— 漏登 0 · 承载行逐位相等 · 无断行表格 · 无非法控制字节")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
