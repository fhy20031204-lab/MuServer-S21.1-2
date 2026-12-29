#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_vtable_resolve.py —— 用 IDA 导出的 vtable / 函数指针，解析 NOSEND-IND 的间接调用。

## 它回答什么

`gs_frame_sweep.py` 的调用图只有**直接** `sub_XXXX(` 边。23 个 `NOSEND-IND` 的子树里有
函数指针调用 ⇒ 「到发送器不通」只对直接图成立。本工具把那些间接调用点**展开成候选目标**，
再问：**这些候选里有没有能到达发送器的？**

## 判据（保守方向必须搞对）

| 结果 | 含义 | 强度 |
|---|---|---|
| `IND-ALL-HIT` | 该槽的**全部**候选都能到发送器 | **强**：这个虚槽必发 |
| `IND-PARTIAL-HIT` | 只有部分候选能到 | **弱**：不能排除，也不足以断言（看过近似比例） |
| `IND-NO-SEND` | 有候选、**没有一个**能到发送器 | **强**：过近似都到不了 ⇒ 这个间接调用不是发送 |
| `IND-AMBIGUOUS` | 存在 `call reg` / `call [reg+reg]` 等解不出的点 | 结论不成立 |
| `IND-EMPTY` | 有站点但解不出目标（多为 IAT=0 的外部导入） | 外部函数，不可能是本进程的发送器 |
| `IND-NONE` | 子树里**零**间接调用 | **正面结论**：直接图就是完整图 |
| **`IND-EXACT-HIT`** | 类型数据流把**每一条**都钉死，且目标能到发送器 | **强**：这条虚调用确实会发 |
| **`IND-EXACT-NO-SEND`** | 类型数据流把**每一条**都钉死，且目标到不了发送器 | **强**：这条虚调用不是发送 |

★ 只有 `IND-NO-SEND` / `IND-ALL-HIT` 是**正面结论**；`IND-PARTIAL-HIT` 必须带比例引用。

用法：
    python S21-GameServer/tools/gs_vtable_resolve.py [--export X.json] [--tsv out.tsv]
"""
from __future__ import annotations

import argparse
import csv
import io
import json
import os
import sys
from collections import Counter, defaultdict, deque

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DOCS = os.path.join(ROOT, "S21-GameServer", "docs")
EXPORT = os.path.join(ROOT, ".ida-mcp", "_vtable_export.json")
EDGES = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")
SWEEP = os.path.join(DOCS, "gs_frame_sweep.tsv")
OUT = os.path.join(ROOT, ".ida-mcp", "_vtable_resolve.tsv")

# ★ 调用图与发送器集合**必须与横扫同源**：边表是 `caller\tcallee\ttype\tcallsite`、
#   地址是**无 0x 的 hex**、首行是表头。自写一个解析器就会像第一版那样把 `140001000`
#   按十进制读 ⇒ caller 只剩 604 个（横扫是 16,304）、子树全变 1 个节点、判决全假。
sys.path.insert(0, HERE)
import gs_frame_sweep as SW          # noqa: E402

SENDERS = SW.SENDERS
MAXDEPTH = 6
MAX_CAND = 400          # 候选超过这个数就判 AMBIGUOUS（同槽全表太宽，判不动）

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass


def load_adj():
    """★ 直接用横扫的 loader（同源口径，见文件头注的踩坑记录）。"""
    return SW.load_adj()


def load_units():
    with io.open(SWEEP, encoding="utf-8") as fh:
        lines = [l for l in fh if not l.startswith("#")]
    return list(csv.DictReader(lines, delimiter="\t"))


def min_depth(adj, start, maxd=MAXDEPTH):
    q, seen = deque([(start, 0)]), {start}
    while q:
        node, d = q.popleft()
        if d >= maxd:
            continue
        for nx in adj.get(node, ()):
            if nx in SENDERS:
                return d + 1, nx
            if nx not in seen:
                seen.add(nx)
                q.append((nx, d + 1))
    return None, None


def subtree(adj, start, maxd=MAXDEPTH):
    q, seen = deque([(start, 0)]), {start}
    while q:
        node, d = q.popleft()
        if d >= maxd:
            continue
        for nx in adj.get(node, ()):
            if nx not in seen:
                seen.add(nx)
                q.append((nx, d + 1))
    return seen


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--export", default=EXPORT)
    ap.add_argument("--tsv", default=OUT)
    args = ap.parse_args(argv)

    if not os.path.exists(args.export):
        print("✗ 缺导出件：%s（先跑 tools/ida_scripts/export_vtable.py）" % args.export)
        return 2
    exp = json.load(io.open(args.export, encoding="utf-8"))
    if not exp.get("ok"):
        print("✗ 导出件 ok=false：%s" % exp.get("err", "")[:300])
        return 2

    # ── vtable 槽表：slot 序号 → 候选目标集合（★ 刀18：带 RTTI 类名）──
    slotmap = defaultdict(set)
    slotcls = defaultdict(Counter)
    tgtcls = defaultdict(set)
    for v in exp.get("vtables") or []:
        base, slots = v[0], v[1]
        cls = (v[3] if len(v) > 3 else "") or "(unnamed)"
        for i, tgt in enumerate(slots):
            t = int(tgt, 16)
            slotmap[i].add(t)
            slotcls[i][cls] += 1
            tgtcls[t].add(cls)
    print("导出：函数 %d · 指令 %d · 间接调用 %d · vtable %d（槽 %d，**有 RTTI 名 %d**）· 数据段代码指针 %d"
          % (exp.get("nfuncs", 0), exp.get("ncode_insns", 0), exp.get("nindirect", 0),
             exp.get("nvtable", 0), exp.get("nslot", 0), exp.get("nvtable_named", 0),
             exp.get("nptrdata", 0)))
    print("槽表：%d 个槽位有候选（槽 0 最多 %d 个）"
          % (len(slotmap), max((len(v) for v in slotmap.values()), default=0)))
    lib_cls = sum(1 for v in (exp.get("vtables") or [])
                  if len(v) > 3 and any(k in (v[3] or "") for k in
                                        ("std", "ATL", "boost", "asio", "CryptoPP")))
    print("RTTI 类族：库类型（std/ATL/boost/asio/CryptoPP）%d / 全部 %d"
          % (lib_cls, exp.get("nvtable", 0)))

    # ── 刀19：精确解析（块内类型数据流的产物）──
    vtslots = {}
    for v in exp.get("vtables") or []:
        vtslots[int(v[0], 16)] = [int(x, 16) for x in v[1]]
    exact = {}
    for row in exp.get("resolved") or []:
        # [func, call_ea, vt, slot]
        exact[int(row[1], 16)] = (int(row[2], 16), int(row[3]))
    print("类型数据流：全局对象类型 %d 个 · **精确解析的间接调用点 %d 个**"
          % (exp.get("nglobal_types", 0), exp.get("nresolved", 0)))

    # ── 间接调用点按函数归并 ──
    byfunc = defaultdict(list)
    kinds = Counter()
    for row in exp.get("indirect") or []:
        fea = int(row[0], 16)
        byfunc[fea].append(row)
        kinds[row[2]] += 1
    print("含间接调用的函数：%d（其中 func=0 的 %d 个站点）"
          % (len(byfunc), sum(1 for r in exp.get("indirect") or [] if r[0] == "0x0")))
    print("间接调用形态：%s" % " · ".join("%s %d" % kv for kv in kinds.most_common()))

    adj = load_adj()
    print("直接调用图：%d 个 caller" % len(adj))

    units = [r for r in load_units() if r["ledger_stage"] == "U-L2"]
    rows, cnt = [], Counter()
    for r in sorted(units, key=lambda x: x["unit"]):
        h = r["handler"]
        addr = int(h, 16) if h.startswith("0x") else 0
        sub = subtree(adj, addr)
        sites, unresolved, cands, slots_used = [], [], set(), set()
        n_exact = 0
        for f in sub:
            for row in byfunc.get(f, ()):
                kind, disp = row[2], int(row[3])
                cea = int(row[1], 16)
                # ★ 刀19：先看类型数据流有没有把这一条钉死
                if cea in exact:
                    vt, slot = exact[cea]
                    lst = vtslots.get(vt) or []
                    if 0 <= slot < len(lst):
                        sites.append(row)
                        cands.add(lst[slot])
                        slots_used.add(slot)
                        n_exact += 1
                        continue
                sites.append(row)
                if kind in ("mem", "reg-mem", "reg-imm"):
                    tgt = int(row[5], 16)
                    if tgt:
                        cands.add(tgt)
                elif kind in ("displ", "reg-displ"):
                    if disp < 0 or disp % 8:
                        unresolved.append(row)
                        continue
                    idx = disp // 8
                    slots_used.add(idx)
                    s = slotmap.get(idx) or set()
                    if not s:
                        unresolved.append(row)
                    elif len(s) > MAX_CAND:
                        unresolved.append(row)
                    else:
                        cands |= s
                else:                       # phrase / reg（回溯失败）
                    unresolved.append(row)

        hit = []
        for c in cands:
            d, via = min_depth(adj, c)
            if d:
                hit.append((c, d))

        # ★ 刀18：把 RTTI 类名带上 —— 候选集里到底混了哪些类
        hit_cls = sorted({k for h, _ in hit for k in tgtcls.get(h, ())})
        cand_cls = Counter()
        for c in cands:
            for k in tgtcls.get(c, ()):
                cand_cls[k] += 1

        # ★ 判据必须报**命中比例**：候选集是「全体 vtable 同槽」的过近似，
        #   若 74 个候选里只有 1 个能到发送器，`MAY-SEND` 几乎没有信息量。
        if not sites:
            v = "IND-NONE"             # 子树里**零**间接调用 ⇒ 直接图就是完整图（正面结论）
        elif n_exact == len(sites):
            # ★ 刀19：**每一条都被类型数据流钉死** ⇒ 强结论
            v = "IND-EXACT-HIT" if hit else "IND-EXACT-NO-SEND"
        elif hit and len(hit) == len(cands):
            v = "IND-ALL-HIT"          # 全部候选都能到发送器 ⇒ 该槽必发（强）
        elif hit:
            v = "IND-PARTIAL-HIT"      # 部分命中 ⇒ 不能排除，但也不足以断言
        elif unresolved:
            v = "IND-AMBIGUOUS"
        elif cands:
            v = "IND-NO-SEND"          # 有候选、全到不了发送器（强）
        else:
            v = "IND-EMPTY"            # 有站点但解不出目标（多为 IAT=0 的外部导入）
        cnt[(r["verdict"], v)] += 1
        rows.append({"unit": r["unit"], "verdict": r["verdict"], "vtable_verdict": v,
                     "handler": h, "subtree": len(sub), "sites": len(sites),
                     "exact": n_exact,
                     "cands": len(cands), "unresolved": len(unresolved),
                     "hit": len(hit),
                     "ratio": ("%d/%d" % (len(hit), len(cands))) if cands else "-",
                     "slots": " ".join(str(x) for x in sorted(slots_used)) or "-",
                     "hit_cls": " ".join(hit_cls[:6]) or "-",
                     "cand_cls": " ".join("%s×%d" % kv for kv in cand_cls.most_common(4)) or "-",
                     "may_send": " ".join("0x%X(%d跳)" % (c, d) for c, d in hit[:4]),
                     "note": "" if v != "IND-AMBIGUOUS" else
                             "%d 处解不出（%s）" % (len(unresolved),
                                                   unresolved[0][2] if unresolved else "-")})

    cols = ["unit", "verdict", "vtable_verdict", "handler", "subtree", "sites", "exact",
            "cands", "unresolved", "hit", "ratio", "slots", "hit_cls", "cand_cls",
            "may_send", "note"]
    with io.open(args.tsv, "w", encoding="utf-8", newline="") as fh:
        fh.write("# 间接调用解析（gs_vtable_resolve.py 直出）—— 一行 = 一个 U-L2 单元\n")
        fh.write("# IND-NO-SEND / IND-ALL-HIT 是**正面结论**；IND-PARTIAL-HIT 必须带 ratio 引用\n")
        w = csv.DictWriter(fh, fieldnames=cols, delimiter="\t", lineterminator="\n")
        w.writeheader()
        for r in rows:
            w.writerow(r)

    print("\n== 判决（横扫 verdict × 间接解析）==")
    for k, v in sorted(cnt.items(), key=lambda kv: (kv[0][0], kv[0][1])):
        print("   %-30s %3d" % (str(k), v))

    print("\n== IND-NO-SEND（过近似都到不了发送器 ⇒ 这个间接调用不是发送）==")
    good = [r for r in rows if r["vtable_verdict"] == "IND-NO-SEND"]
    for r in good:
        print("   %-10s 子树 %-3d 站点 %-2d 候选 %-3d"
              % (r["unit"], r["subtree"], r["sites"], r["cands"]))
    print("   小计 %d" % len(good))

    print("\n== IND-EXACT-HIT（类型钉死 + 目标能到发送器 ⇒ 这条虚调用确实会发）==")
    for r in [x for x in rows if x["vtable_verdict"] == "IND-EXACT-HIT"]:
        print("   %-10s exact=%d/%d %s" % (r["unit"], r["exact"], r["sites"], r["may_send"]))
    print("\n== IND-EXACT-NO-SEND（类型钉死 + 目标到不了发送器）==")
    for r in [x for x in rows if x["vtable_verdict"] == "IND-EXACT-NO-SEND"]:
        print("   %-10s exact=%d/%d 候选类: %s"
              % (r["unit"], r["exact"], r["sites"], r["cand_cls"][:50]))
    print("\n== IND-PARTIAL-HIT（不能排除；看 ratio 与类族判强弱）==")
    for r in [x for x in rows if x["vtable_verdict"] == "IND-PARTIAL-HIT"]:
        print("   %-10s ratio=%-7s slot=%-3s 命中类: %-34s 候选类: %s"
              % (r["unit"], r["ratio"], r["slots"], r["hit_cls"][:34], r["cand_cls"][:52]))
    print("\n== IND-ALL-HIT（该槽必发）==")
    for r in [x for x in rows if x["vtable_verdict"] == "IND-ALL-HIT"]:
        print("   %-10s ratio=%-7s %s" % (r["unit"], r["ratio"], r["may_send"]))
    print("\n写出：%s" % os.path.relpath(args.tsv, ROOT))
    return 0


if __name__ == "__main__":
    sys.exit(main())
