#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""GS 函数登记表 —— 生成器 + 查询器（2026-09-27 第一百一十五轮立）。

★ 为什么需要它
   本仓文档 2.96 MB，其中 GS 总账 780 KB + 代码地图 461 KB = **42%**，且两者都是
   **按轮次追加**的流水账 ⇒ 越写越大、越难查（★ 2026-10-17 订正：此处原写「GS 源码才 44,384 行 ≈ 1.5 MB」，
   实测已 49,516 行（已跟踪）/ 50,067（含未跟踪）—— 「工具的体量比喻」也会腐，现值一律现跑
   `tools/gs_size_census.py`，本行不再承载行数）。
   真正该有的入口是**按对象（函数）查阅**。本表就是那层入口：

       伪码库（证据源）  →  【函数登记表】  →  详细文档（详情页）
       43,465 函数/40 MB     一行一个函数        总账 / 代码地图 / 取证档

★ 收录规则（不是 43,465 全收 —— 绝大多数与重写目标无关）
   必须收录：① `_lua_api_roster.tsv` 里有一手 Lua 名的
             ② `_r110_caller_names.tsv` 里已定名的
             ③ `S21-GameServer/src/*.cs` 里被代码注释引用到的
   另加 `--all`：把「只在文档里出现过」的也收进来（信息量低，默认不收）

用法：
    python tools/gs_func_index.py --build          # 重新生成 gs_function_registry.tsv
    python tools/gs_func_index.py --stats          # 只打印统计
    python tools/gs_func_index.py 0x1403FCC60      # 查地址
    python tools/gs_func_index.py AddPoint         # 按名 / 语义 / 备注模糊查
    python tools/gs_func_index.py --doc 代码地图    # 查「哪些函数在那份文档里」
"""
import io
import json
import os
import re
import sys
from glob import glob

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))  # 仓根
IDA = os.path.join(ROOT, "ida_pseudo")
IDAMCP = os.path.join(ROOT, ".ida-mcp")
SRC = os.path.join(ROOT, "S21-GameServer", "src")
OUT = os.path.join(ROOT, "S21-GameServer", "docs", "gs_function_registry.tsv")

# 6 个服务的伪码库（dir 名 → 显示名）
LIBS = [
    ("GameServer_pseudo", "GS"),
    ("ds_pseudo", "DS"),
    ("ConnectServer_pseudo", "Connect"),
    ("EXDataServer_pseudo", "EXDS"),
    ("JoinServer_pseudo", "Join"),
    ("ChatServer_pseudo", "Chat"),
]

FUNC_RE = re.compile(r"\bsub_([0-9A-Fa-f]{6,})\b")
SKIP_EXT = (".dll", ".exe", ".pdb", ".i64", ".id0", ".id1", ".id2", ".nam", ".til", ".png", ".jpg")

HEADER = ["addr", "lib", "pseudo", "lua_name", "semantic", "evidence", "src_refs", "docs", "notes"]


def canon(s):
    """★ 归一化键：伪码库用 `0x1403FCC60`、名册/文档用 `sub_1403FCC60` ——
    不归一化就会「715 行报无伪码」（本件第一版就是这么错的）。"""
    s = s.strip().lower()
    for pre in ("sub_", "0x"):
        if s.startswith(pre):
            s = s[len(pre):]
    return s


def show(c):
    """canon 键 → 展示用地址 `0x1403FCC60`。"""
    return "0x" + c.upper()


def _read(path):
    try:
        return io.open(path, encoding="utf-8-sig", errors="replace").read()
    except Exception:
        return ""


def scan_pseudo():
    """→ {addr_lower: (lib, pseudo_len)}"""
    out = {}
    for dirname, short in LIBS:
        for p in glob(os.path.join(IDA, dirname, "*.json")):
            try:
                j = json.load(io.open(p, encoding="utf-8", errors="replace"))
            except Exception:
                continue
            if not isinstance(j, dict):
                continue
            for k, v in j.items():
                if not k.lower().startswith("0x"):
                    continue
                out.setdefault(canon(k), (short, len(v) if isinstance(v, str) else 0))
    return out


def load_roster():
    """一手 Lua 名册 → {addr_lower: name}"""
    out = {}
    p = os.path.join(IDAMCP, "_lua_api_roster.tsv")
    if not os.path.exists(p):
        return out
    for line in _read(p).splitlines():
        parts = line.split("\t")
        if len(parts) >= 2 and parts[0].lower().startswith("sub_"):
            out[canon(parts[0])] = parts[1].strip()
    return out


def load_r110():
    """定名表 → {addr_lower: (semantic, evidence, note)}

    ★ 2026-11-05：除第一百一十轮表外，另读第 2 批盲区定名表
      `.ida-mcp/_gs_naming_20261105.tsv`（同格式）。后者优先级更高（后写覆盖），
      用来承载「文档提过但未入账」的 ≥2KB 函数定名 —— 这些地址既不在 Lua 名册、
      也不在 r110、也没有 src 引用，只能靠定名表进入 keep；不单开一张表就要
      往 110 轮的历史件里混写，账会失真。
    """
    out = {}
    for name in ("_r110_caller_names.tsv", "_gs_naming_20261105.tsv"):
        p = os.path.join(IDAMCP, name)
        if not os.path.exists(p):
            continue
        for line in _read(p).splitlines():
            if not line.startswith("0x"):
                continue
            parts = line.split("\t")
            if len(parts) >= 4:
                out[canon(parts[0])] = (parts[1].strip(), parts[2].strip(), parts[3].strip())
    return out


def scan_texts():
    """扫全仓文本 → ({addr: set(doc_basename)}, {addr: set(src_file)})"""
    docs, srcs = {}, {}
    # 已跟踪 + 未跟踪未忽略
    import subprocess
    # ★ 必须显式 encoding：git 对非 ASCII 路径直出 UTF-8 字节，而 `text=True` 不带 encoding 时
    #   走系统 ACP（本机 GBK）⇒ 32 个中文名文件解码失败 ⇒ reader 线程抛 UnicodeDecodeError
    #   ⇒ `.stdout` 变成 None ⇒ 这里报 `'NoneType' object has no attribute 'split'`。
    #   第一百三十轮实测：该崩溃让 G8 在「登记表根本没漂」的树上也照样红。
    tracked = subprocess.run(["git", "ls-files"], cwd=ROOT, capture_output=True, text=True,
                             encoding="utf-8", errors="replace").stdout.split()
    untracked = subprocess.run(["git", "ls-files", "--others", "--exclude-standard"],
                               cwd=ROOT, capture_output=True, text=True,
                               encoding="utf-8", errors="replace").stdout.split()
    for rel in tracked + untracked:
        low = rel.lower()
        if low.endswith(SKIP_EXT):
            continue
        if not low.endswith((".md", ".tsv", ".py", ".c", ".h", ".json", ".txt", ".cs")):
            continue
        if "/ida_pseudo/" in "/" + low.replace("\\", "/"):
            continue          # 伪码库本身不算「文档提到」
        # ★ 跨服底稿排除（2026-09-29 拍板）：其他服（CS/Chat/EXDS/JS/DS）的 .ida-mcp 底稿
        #   与 GS 同 VA 空间撞号（EXDS 的 sub_140011FD0 ≠ GS 的 sub_140011FD0），它们的 `sub_`
        #   提及不是 GS 函数的证据 ⇒ 不进 docs 列。GS 自有底稿（_r*/_tp/_guild/_gs_*/_probe_* 等）
        #   照常计；其他服新增底稿目录时在此扩表（前缀匹配，目录级）。
        norm = "/" + low.replace("\\", "/")
        if re.match(r"^/\.ida-mcp/_(cs|chat|exds|js|ds)(/|_)", norm):
            continue
        # ★ 自引用排除：登记表与生成器/查询器本身含 `sub_` 字样，否则每一行都会把自己列进 docs
        if os.path.basename(rel) in ("gs_function_registry.tsv", "gs_func_index.py",
                                     "gs_callgraph.py", "_r117_ida_callgraph.py",
                                     # 2026-10-18 刀4：台账结构门只谈「两处承载」，不是函数证据
                                     "gs_ledger_integrity.py"):
            continue
        # ★ 机读账排除（2026-10-18 刀3）：服务端 `docs/*.tsv` 是**生成物**，一行一个 handler 地址；
        #   让它们进 docs 列会把「机器账」冒充成「文档证据」，且每次重生成都要连带重建登记表。
        #   口径：**只有 .md 与人工底稿算文档**；机器账要引用某函数，去看它自己的 evidence 列。
        if rel.endswith(".tsv") and "/S21-GameServer/docs/" in "/" + rel.replace("\\", "/"):
            continue
        p = os.path.join(ROOT, rel)
        if not os.path.exists(p):
            continue
        t = _read(p)
        if "sub_" not in t:
            continue
        base = os.path.basename(rel)
        is_src = "/src/" in "/" + rel.replace("\\", "/") and rel.endswith(".cs")
        for m in FUNC_RE.finditer(t):
            key = canon("sub_" + m.group(1))
            (srcs if is_src else docs).setdefault(key, set()).add(base)
    return docs, srcs


def build(include_doc_only=False, write=True):
    pseudo = scan_pseudo()
    roster = load_roster()
    r110 = load_r110()
    docs, srcs = scan_texts()

    # ★ 保留人工列（semantic / evidence / notes）：重建**不得**覆盖人工填写的内容。
    #   本件第一版直接整表重写 ⇒ 人工填的语义会在下一次 --build 时全部丢失。
    manual = {}
    if os.path.exists(OUT):
        for r in load_registry():
            if r["semantic"] or r["evidence"] or r["notes"]:
                manual[canon(r["addr"])] = (r["semantic"], r["evidence"], r["notes"])

    addrs = set(pseudo)
    keep = set(roster) | set(r110) | set(srcs)
    if include_doc_only:
        keep |= set(docs)
    rows = []
    for a in sorted(addrs | keep):
        lib, plen = pseudo.get(a, ("", -1))
        if a not in keep and not include_doc_only:
            continue
        if plen < 0:
            status = "无伪码"
        elif plen == 0:
            status = "反编译失败"
        elif plen < 40:
            status = "超短(疑thunk)"
        else:
            status = "伪码OK(%d)" % plen
        # 语义优先级：人工列 > 第 110 轮定名表 > 空
        m_sem, m_ev, m_note = manual.get(a, ("", "", ""))
        sem, ev, note = r110.get(a, ("", "", ""))
        rows.append([
            show(a), lib, status, roster.get(a, ""),
            m_sem or sem, m_ev or ev,
            ",".join(sorted(srcs.get(a, ()))),
            ",".join(sorted(docs.get(a, ()))),
            m_note or note,
        ])
    if write:   # ★ --check 时**不得**写盘，否则门会把「漂移」顺手抹平、永远绿（本件第一版就是这毛病）
        io.open(OUT, "w", encoding="utf-8-sig", newline="").write(
            "\n".join(["\t".join(HEADER)] + ["\t".join(r) for r in rows]) + "\n")
    return rows


def load_registry():
    rows = []
    if not os.path.exists(OUT):
        return rows
    for i, line in enumerate(_read(OUT).splitlines()):
        if i == 0 or not line.strip():
            continue
        parts = (line.split("\t") + [""] * 9)[:9]
        rows.append(dict(zip(HEADER, parts)))
    return rows


def main():
    args = sys.argv[1:]
    if not args or args[0] in ("-h", "--help"):
        print(__doc__)
        return
    if args[0] == "--build":
        rows = build(include_doc_only=("--all" in args))
        print("已生成 %s —— %d 行" % (OUT, len(rows)))
        return
    if args[0] == "--check":
        # ★ G8 判据：登记表的**自动列**必须与当前仓库一致（人工列 semantic/evidence/notes 不比）。
        #   自动列 = addr/lib/pseudo/lua_name/src_refs/docs。任一列漂了就报红 ⇒ 逼你重跑 --build。
        old = {canon(r["addr"]): r for r in load_registry()}
        new = build(include_doc_only=("--all" in args), write=False)
        drift = []
        for r in new:
            c = canon(r[0])
            o = old.get(c)
            if o is None:
                drift.append("新增未登记: %s" % r[0])
                continue
            for idx, col in ((1, "lib"), (2, "pseudo"), (3, "lua_name"), (6, "src_refs"), (7, "docs")):
                if o[col] != r[idx]:
                    drift.append("%s 的 %s 不符：表写 %r vs 直出 %r" % (r[0], col, o[col], r[idx]))
        for c in old:
            if c not in {canon(r[0]) for r in new}:
                drift.append("表里有、直出没有: %s" % show(c))
        if drift:
            print("G8 登记表新鲜度 —— 漂移 %d 处（前 20）:" % len(drift))
            for d in drift[:20]:
                print("   " + d)
            print("修法：python S21-GameServer/tools/gs_func_index.py --build")
            raise SystemExit(1)
        print("G8 登记表新鲜度 —— %d 行自动列与直出一致" % len(new))
        return
    rows = load_registry()
    if not rows:
        print("登记表不存在，先跑 --build")
        return
    if args[0] == "--stats":
        from collections import Counter
        print("总行数      :", len(rows))
        print("按伪码状态  :", dict(Counter(r["pseudo"].split("(")[0] for r in rows)))
        print("有一手 Lua 名:", sum(1 for r in rows if r["lua_name"]))
        print("有语义      :", sum(1 for r in rows if r["semantic"]))
        print("被 src 引用 :", sum(1 for r in rows if r["src_refs"]))
        return
    if args[0] == "--doc":
        key = args[1]
        hit = [r for r in rows if key in r["docs"]]
        print("文档「%s」提到 %d 个函数：" % (key, len(hit)))
        for r in hit:
            print("  %-14s %-26s %s" % (r["addr"], r["lua_name"] or "-", r["semantic"] or ""))
        return
    # 查询
    q = args[0].lower()
    hit = [r for r in rows
           if q in r["addr"].lower() or canon(r["addr"]) == canon(args[0])
           or q in r["lua_name"].lower()
           or q in r["semantic"].lower() or q in r["notes"].lower()]
    if not hit:
        print("没找到:", args[0])
        return
    # ★ 顺带带上调用关系（数据来自 IDA 导出的调用图；缺则静默跳过）
    cg_callers, cg_callees = {}, {}
    edge = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")
    if os.path.exists(edge):
        for i, line in enumerate(_read(edge).splitlines()):
            if i == 0 or not line.strip():
                continue
            p = line.split("\t")
            if len(p) < 3 or p[2].strip() not in ("17", "19"):
                continue
            cg_callers.setdefault(canon(p[1]), 0)
            cg_callers[canon(p[1])] += 1
            cg_callees.setdefault(canon(p[0]), 0)
            cg_callees[canon(p[0])] += 1
    for r in hit[:20]:
        print("=" * 72)
        print("%s  [%s]  %s" % (r["addr"], r["lib"] or "?", r["pseudo"]))
        if r["lua_name"]:
            print("  一手名  :", r["lua_name"])
        if r["semantic"]:
            print("  语义    :", r["semantic"], "(证据 %s)" % (r["evidence"] or "?"))
        c = canon(r["addr"])
        if c in cg_callers or c in cg_callees:
            print("  调用图  : 被 %d 个调用者调 ／ 调 %d 个"
                  % (cg_callers.get(c, 0), cg_callees.get(c, 0)))
        if r["src_refs"]:
            print("  我方件  :", r["src_refs"])
        if r["docs"]:
            print("  文档    :", r["docs"])
        if r["notes"]:
            print("  备注    :", r["notes"][:200])
    if len(hit) > 20:
        print("… 共 %d 条" % len(hit))


if __name__ == "__main__":
    main()
