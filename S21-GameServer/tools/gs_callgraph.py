#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""GS 调用图 —— 查询器（2026-09-27 第一百一十七轮立）。

★ 数据来源：`.ida-mcp/_r117_callgraph_edges.tsv`
  —— 由 `.ida-mcp/_r117_ida_callgraph.py` 经 **IDA 通道**导出（`XrefsTo(函数入口)` + `get_func(调用点)`）。
  ⚠ **绝不要用伪码文本 grep 代替**：本仓实测幻影会放大数倍（`sub_1404018B0` 的调用点 250 → 59）。
  ⚠ 边表**只在二进制变更时才需重导**；导出脚本已入库，可复现。

用法：
    python tools/gs_callgraph.py --stats
    python tools/gs_callgraph.py callers 0x1403FCC60      # 谁调它
    python tools/gs_callgraph.py callees 0x1404162C0      # 它调谁
    python tools/gs_callgraph.py --up   0x1403FCC60 6     # 向上闭包（限深 6）
    python tools/gs_callgraph.py --down 0x1404162C0 6     # 向下闭包
    python tools/gs_callgraph.py --to-cg 0x1403FCC60      # ★ 向上走到 CG 分发器 ⇒ 给出可达的 CG 码
    python tools/gs_callgraph.py --path 0x1404162C0 0x1403FCC60
"""
import io
import os
import re
import sys
from collections import defaultdict, deque

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EDGES = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")
NAMES = os.path.join(ROOT, ".ida-mcp", "_r117_func_names.tsv")
CGTSV = os.path.join(ROOT, ".ida-mcp", "_gs_cg_case_strings.tsv")
REG = os.path.join(ROOT, "S21-GameServer", "docs", "gs_function_registry.tsv")

# CG 分发器（本仓一手：`sub_1404162C0` = CG 一级分发器）
CG_DISPATCHER = "1404162C0"


def canon(s):
    s = s.strip().lower()
    for pre in ("sub_", "0x"):
        if s.startswith(pre):
            s = s[len(pre):]
    return s


def show(c):
    return "0x" + c.upper()


def load():
    """★ 边按 xref 类型分流：`17`=call-near · `19`=jump-near（真调用边）；
    `1`=data（函数指针被引用，如 Lua 注册表 —— 单独存，**不算调用**）；
    `caller=0` 表示引用点不在任何函数体内（典型是数据段里的函数指针表）。"""
    callers, callees, names = defaultdict(set), defaultdict(set), {}
    data_refs = defaultdict(set)
    if not os.path.exists(EDGES):
        print("⛔ 边表不存在：%s" % os.path.relpath(EDGES, ROOT))
        print("   先跑 IDA 导出：.ida-mcp/_r117_ida_callgraph.py（见该文件头）")
        raise SystemExit(1)
    for i, line in enumerate(io.open(EDGES, encoding="utf-8-sig").read().splitlines()):
        if i == 0 or not line.strip():
            continue
        p = line.split("\t")
        if len(p) < 3:
            continue
        a, b, ty = canon(p[0]), canon(p[1]), p[2].strip()
        if ty in ("17", "19"):
            callers[b].add(a)
            callees[a].add(b)
        elif ty == "1":
            data_refs[b].add(a)
    if os.path.exists(NAMES):
        for i, line in enumerate(io.open(NAMES, encoding="utf-8-sig").read().splitlines()):
            if i == 0 or not line.strip():
                continue
            p = line.split("\t")
            if len(p) >= 2:
                names[canon(p[0])] = p[1]
    return callers, callees, names, data_refs


def load_cg():
    """CG 表 → {handler_addr: [(code, subcode), …]}

    ★★ 用**分发器自身的 switch**（`_gs_state_CG_disp.c`）解析，**不用** `_gs_cg_case_strings.tsv`
    的 callees 列 —— 后者表头自己写着「按码的归属**不可靠**，case 体并非按码序排列、区间会互相吞并」。
    本件第一版就是误用了那张表，`--to-cg 0x1403FCC60`（加点）报出 `CG 0x00`，而正确答案是 **F3 06**。

    分发器结构（实测缩进）：
        `      case 243LL:`        ← 6 空格 = 一级 CG 码（十进制）
        `          switch ( a2[3] )`  ← 码族的二级判别字节
        `            case 0u:`     ← 12 空格 = 子码
        `              sub_XXXX(...)`  ← 14 空格 = handler
    """
    out = defaultdict(list)
    p = os.path.join(ROOT, ".ida-mcp", "_gs_state_CG_disp.c")
    if not os.path.exists(p):
        return out
    # ★ 按**缩进栈**解析（不用写死缩进）：实测内层 case 的缩进**有 10 也有 12**
    #   ⇒ 本件第一版写死 12，只抓到 25 个 handler / 5 个码（真值 136 个一级码）。
    stack = []          # [(indent, code, sub)]
    for line in io.open(p, encoding="utf-8-sig", errors="replace").read().splitlines():
        m = re.match(r"^(\s*)case (\d+)LL:", line)
        if m:
            ind = len(m.group(1))
            while stack and stack[-1][0] >= ind:
                stack.pop()
            stack.append((ind, int(m.group(2)), None))
            continue
        m = re.match(r"^(\s*)case (0x[0-9A-Fa-f]+|\d+)u:", line)
        if m:
            ind = len(m.group(1))
            while stack and stack[-1][0] >= ind:
                stack.pop()
            parent = stack[-1] if stack else None
            stack.append((ind, parent[1] if parent else None, int(m.group(2), 0)))
            continue
        m = re.match(r"^(\s*)sub_([0-9A-Fa-f]{6,})\s*\(", line)
        if m:
            ind = len(m.group(1))
            cur = None
            for c in reversed(stack):        # 缩进小于本行、最内层的那个 case
                if c[0] < ind:
                    cur = c
                    break
            if cur is not None and cur[1] is not None:
                out[canon("sub_" + m.group(2))].append((cur[1], cur[2]))
    return out


def load_reg():
    out = {}
    if not os.path.exists(REG):
        return out
    for i, line in enumerate(io.open(REG, encoding="utf-8-sig").read().splitlines()):
        if i == 0 or not line.strip():
            continue
        p = (line.split("\t") + [""] * 9)[:9]
        out[canon(p[0])] = p
    return out


def label(c, names, reg):
    r = reg.get(c)
    nm = (r[3] if r and r[3] else "") or names.get(c, "")
    sem = (r[4] if r and r[4] else "")
    s = show(c)
    if nm:
        s += "  " + nm
    if sem:
        s += "  —— " + sem
    return s


def main():
    args = sys.argv[1:]
    if not args or args[0] in ("-h", "--help"):
        print(__doc__)
        return
    callers, callees, names, data_refs = load()
    reg = load_reg()
    if args[0] == "--stats":
        print("边表 :", os.path.relpath(EDGES, ROOT))
        print("  不同 caller :", len(callees))
        print("  不同 callee :", len(callers))
        print("  调用边数    :", sum(len(v) for v in callees.values()))
        print("  data 引用数 :", sum(len(v) for v in data_refs.values()),
              "（函数指针被数据段引用 ⇒ 典型是 Lua 注册表；★ 不是调用）")
        top = sorted(((len(v), k) for k, v in callers.items()), reverse=True)[:8]
        print("  入度 Top8（按调用者数）:")
        for n, k in top:
            print("     %5d  %s" % (n, label(k, names, reg)))
        return
    if args[0] == "--data-refs":
        t = canon(args[1])
        hits = sorted(data_refs.get(t, ()))
        print("%s 的 data 引用点（%d 个；caller=0 表示引用点不在函数体内）:" % (show(t), len(hits)))
        for h in hits[:30]:
            print("   " + (show(h) if h != "0" else "（数据段）"))
        return
    if args[0] == "--leaf-map":
        # ★★ 49 个叶子（= 调 `sub_1404018B0` 的全部函数；第 112 轮经 IDA XrefsTo 复验过）
        #    逐个向上找**最近**的 CG 分发器 handler ⇒ 得到「叶子 ↔ CG 码」映射。
        import json
        p = os.path.join(ROOT, ".ida-mcp", "_gs_callers2.json")
        data = json.load(io.open(p, encoding="utf-8"))
        leaves = sorted(canon(k) for k in data["recalc_1404018B0"]["callers"])
        cg = load_cg()          # ★ 必须先加载（本件第一版漏了 ⇒ NameError）
        out_path = os.path.join(ROOT, ".ida-mcp", "_r118_leaf_cg_map.tsv")
        rows = ["leaf\tsemantic\tcg_code\thandler\tdepth\tour_files"]
        for leaf in leaves:
            r = reg.get(leaf)
            sem = (r[4] if r else "") or ""
            ours = (r[6] if r else "") or ""
            frontier, seen, hit = {leaf}, {leaf}, None
            # ★ d=0 先查**叶子自己**是不是 handler —— 本件第一版漏了这一步，
            #   于是 `CGEnhanceSkillTreePassiveRecv` / `CGItemRepairRecv` / `GCMasterSkillSend`
            #   这些**本身就是 handler** 的叶子全被误报成「无 CG handler」。
            if leaf in cg:
                hit = (0, [leaf])
            for d in range(1, 9):
                if hit:
                    break
                nxt = set()
                for f in frontier:
                    nxt |= callers.get(f, set())
                nxt -= seen
                seen |= nxt
                hs = sorted(f for f in nxt if f in cg)
                if hs:
                    hit = (d, hs)
                    break
                frontier = nxt
            if hit:
                d, hs = hit
                codes = sorted(set("0x%02X%s" % (c, "" if s is None else " %02X" % s)
                                   for h in hs for c, s in cg[h]))
                rows.append("%s\t%s\t%s\t%s\t%d\t%s"
                            % (show(leaf), sem, ",".join(codes),
                               ",".join(show(h) for h in hs), d, ours))
            else:
                rows.append("%s\t%s\t(8 层内无 CG handler)\t\t-\t%s" % (show(leaf), sem, ours))
        io.open(out_path, "w", encoding="utf-8-sig", newline="").write("\n".join(rows) + "\n")
        print("已写 %s —— %d 行" % (os.path.relpath(out_path, ROOT), len(rows) - 1))
        n_hit = sum(1 for r in rows[1:] if "无 CG handler" not in r)
        print("  撞到 CG handler 的 : %d / %d" % (n_hit, len(rows) - 1))
        print("  8 层内无 handler 的 : %d（★ 这些走 tick/战斗等非 CG 入口，是**判决**不是失败）"
              % (len(rows) - 1 - n_hit))
        return
    if args[0] == "--up":
        start, depth = canon(args[1]), int(args[2]) if len(args) > 2 else 6
        seen, fr = {start}, {start}
        for d in range(1, depth + 1):
            nxt = set()
            for f in fr:
                nxt |= callers.get(f, set())
            nxt -= seen
            seen |= nxt
            fr = nxt
            print("  第 %d 层：新增 %4d ｜累计 %4d" % (d, len(nxt), len(seen)))
        print("向上闭包（限深 %d）共 %d 个函数" % (depth, len(seen)))
        return
    if args[0] == "--down":
        start, depth = canon(args[1]), int(args[2]) if len(args) > 2 else 6
        seen, fr = {start}, {start}
        for d in range(1, depth + 1):
            nxt = set()
            for f in fr:
                nxt |= callees.get(f, set())
            nxt -= seen
            seen |= nxt
            fr = nxt
            print("  第 %d 层：新增 %4d ｜累计 %4d" % (d, len(nxt), len(seen)))
        print("向下闭包（限深 %d）共 %d 个函数" % (depth, len(seen)))
        return
    if args[0] == "--to-cg":
        leaf = canon(args[1])
        cg = load_cg()
        # BFS 向上，撞上「CG 分发器的直接 handler」即报告（可多处命中 —— 一个叶子可被多个码路径到达）
        seen, q = {leaf}, deque([(leaf, 0)])
        hits = []
        while q:
            f, d = q.popleft()
            if f in cg:
                hits.append((d, f, cg[f]))
            if d >= 8:
                continue
            for p in callers.get(f, ()):
                if p not in seen:
                    seen.add(p)
                    q.append((p, d + 1))
        if not hits:
            print("向上 8 层未撞到 CG 分发器的直接 handler：%s" % show(leaf))
            return
        hits.sort()
        for d, f, pairs in hits[:12]:
            codes = sorted(set("0x%02X%s" % (c, "" if s is None else " %02X" % s) for c, s in pairs))
            print("距叶子 %d 层：%s" % (d, label(f, names, reg)))
            print("            CG 码 = %s" % ", ".join(codes))
        return
    if args[0] == "--path":
        a, b = canon(args[1]), canon(args[2])
        prev, q = {a: None}, deque([a])
        while q:
            f = q.popleft()
            if f == b:
                break
            for nx in callees.get(f, ()):
                if nx not in prev:
                    prev[nx] = f
                    q.append(nx)
        if b not in prev:
            print("从 %s 不可达 %s（按 callee 方向）" % (show(a), show(b)))
            return
        path, cur = [], b
        while cur is not None:
            path.append(cur)
            cur = prev[cur]
        for i, f in enumerate(reversed(path)):
            print("  %s%s" % ("  " * i + "→ " if i else "", label(f, names, reg)))
        return
    if args[0] in ("callers", "callees"):
        t = canon(args[1])
        table = callers if args[0] == "callers" else callees
        hits = sorted(table.get(t, ()))
        print("%s 的 %s（%d 个）：" % (show(t), "调用者" if args[0] == "callers" else "被调", len(hits)))
        for h in hits:
            print("   " + label(h, names, reg))
        return
    print(__doc__)


if __name__ == "__main__":
    main()
