#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_family_cluster.py —— 把「逐码攻坚」重排成「按族/按编译单元批量攻坚」的规划工具。

## 它解决什么问题

覆盖台账 `docs/gs_coverage_ledger.tsv` 是按 **CG 码** 一行一个排的（136 行）。
逐码做 = 136 次「IDA 取证 → 实装 → 对拍」闭环；已做 26 个，还剩 106 个。
但**原版代码本身不是按码组织的，是按源文件/编译单元组织的** —— 同一族的 handler
在二进制里地址连续、共享同一批助手（守卫 / 回帧构造 / 日志）。

⇒ 把工作单元从「码」换成「地址簇（≈编译单元）」，一次能吃掉 N 码。

## 判据（全部可复算，无一处靠猜）

1. **地址簇**：把有 handler 的码按 handler 地址排序，相邻差值 < `--gap`（默认 0x2000）
   归为同簇。依据：MSVC 同一 .obj 的函数在链接后通常连续排放。
   ⚠ 这是**启发式**，不是铁证 —— 本仓 90 轮已用同一启发式纠过一处定名
   （`Kin:Warehouse`，见流水归档），当时把它叫「地址簇铁证」，**此处只作批次线索**，
   进实装前仍以 IDA/伪码逐函数核对为准。
2. **簇内共享被调**：从调用图 `_r117_callgraph_edges.tsv` 取每个 handler 的直接被调，
   求簇内交集。
3. **专用守卫 vs 通用助手**：交集里按「簇内 fan-in 高 ∧ 全局 fan-in 低」筛出**专用守卫**
   （= 只服务这一族 ⇒ 实现一次即覆盖全族）；全局 fan-in 上千的是通用日志/工具，不算守卫。

## 数据源（缺一不可，且都在盘、不依赖 IDA）

- `S21-GameServer/docs/gs_coverage_ledger.tsv`（覆盖台账，唯一权威源）
- `.ida-mcp/_r117_callgraph_edges.tsv`（调用图，第一百一十七轮导出；只覆盖**直接调用**）

## 用法

    python S21-GameServer/tools/gs_family_cluster.py              # 人读报告
    python S21-GameServer/tools/gs_family_cluster.py --json       # 机读
    python S21-GameServer/tools/gs_family_cluster.py --gap 0x4000 # 放宽簇间距
    python S21-GameServer/tools/gs_family_cluster.py --batch      # 只出「建议批次」

## 口径声明

本工具**不产生新事实**，只对已有两件机读账做重排。任何数字与
`gs_coverage_ledger.tsv` 冲突时以台账为准；阶梯口径以 `gs_gap_reconcile.py` 的 `STAGES` 为准。
"""
import argparse
import csv
import json
import os
import re
import sys
from collections import defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
LEDGER = os.path.join(ROOT, "S21-GameServer", "docs", "gs_coverage_ledger.tsv")
CALLGRAPH = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")

DEFAULT_GAP = 0x2000
# 全局 fan-in 超过此值 ⇒ 判为通用工具（日志/字符串/通用助手），不是族专用守卫
GENERIC_FANIN = 200


def addr_of(s):
    m = re.search(r"sub_([0-9a-fA-F]+)", s or "")
    return int(m.group(1), 16) if m else None


def load_ledger():
    with open(LEDGER, encoding="utf-8") as f:
        return list(csv.DictReader(f, delimiter="\t"))


def load_callgraph():
    callees, callers = defaultdict(set), defaultdict(set)
    with open(CALLGRAPH, encoding="utf-8") as f:
        for line in f:
            p = line.rstrip("\n").split("\t")
            if len(p) < 2 or p[0] == "caller":
                continue
            try:
                c, e = int(p[0], 16), int(p[1], 16)
            except ValueError:
                continue
            callees[c].add(e)
            callers[e].add(c)
    return callees, callers


def build(rows, callees, callers, gap):
    located = []
    for r in rows:
        a = addr_of(r["handler"])
        if a:
            located.append({
                "addr": a, "code": r["internal_code"], "name": r["name"] or "-",
                "domain": r["domain"] or "-", "stage": r["stage"],
            })
    located.sort(key=lambda x: x["addr"])

    clusters = []
    cur = [located[0]] if located else []
    for p in located[1:]:
        if p["addr"] - cur[-1]["addr"] < gap:
            cur.append(p)
        else:
            clusters.append(cur); cur = [p]
    if cur:
        clusters.append(cur)

    out = []
    for c in clusters:
        same_handler = len({m["addr"] for m in c}) == 1
        sets = [callees.get(m["addr"], set()) for m in c]
        sets = [s for s in sets if s]
        shared = set.intersection(*sets) if sets else set()
        guards, generic = [], []
        # ★ 同 handler 组：N 个码指向**同一个函数** ⇒ 它的被调是「这个函数自己的被调」，
        #   不是「N 个 handler 的共享守卫」⇒ 不得当成族专用守卫（否则假阳性）。
        if not same_handler:
            for e in shared:
                infan = sum(1 for s in sets if e in s)
                gfan = len(callers.get(e, ()))
                rec = {"addr": hex(e), "in_cluster": infan, "global_fanin": gfan,
                       "kind": "专用守卫" if gfan < GENERIC_FANIN else "通用助手"}
                (guards if gfan < GENERIC_FANIN else generic).append(rec)
        guards.sort(key=lambda x: (x["global_fanin"], -x["in_cluster"]))
        generic.sort(key=lambda x: -x["global_fanin"])
        out.append({
            "kind": "同handler组" if same_handler else "地址簇",
            "domain": c[0]["domain"],
            "size": len(c),
            "start": hex(c[0]["addr"]), "end": hex(c[-1]["addr"]),
            "span": hex(c[-1]["addr"] - c[0]["addr"]),
            "codes": [{"code": m["code"], "name": m["name"], "stage": m["stage"]} for m in c],
            "stages": sorted({m["stage"] for m in c}),
            "guards": guards, "generic": generic,
        })
    out.sort(key=lambda x: (-x["size"], x["start"]))
    return located, out


def stage_tally(rows):
    t = defaultdict(int)
    for r in rows:
        t[r["stage"].split()[0] if r["stage"] else "?"] += 1
    return dict(sorted(t.items()))


def report(located, clusters, rows):
    L = []
    tally = stage_tally(rows)
    multi = [c for c in clusters if c["size"] >= 2 and c["kind"] == "地址簇"]
    sameh = [c for c in clusters if c["kind"] == "同handler组" and c["size"] >= 2]
    backlog = sum(1 for r in rows if r["stage"].startswith(("L1", "L2")))
    L.append(f"台账 {len(rows)} 行 · 阶梯分布 {tally}")
    L.append(f"有 handler 的码 {len(located)} → 分组 {len(clusters)}"
             f"（真地址簇 {len([c for c in clusters if c['kind']=='地址簇'])} · 同handler组 {len(sameh)}）")
    L.append(f"多码地址簇 {len(multi)} · 待办池（L1+L2） {backlog} 码")
    L.append("")
    if sameh:
        L.append("=== 同 handler 组（N 码共用一个函数 ⇒ 多半是共享 sink/兜底，先判它是不是真 handler）===")
        for c in sorted(sameh, key=lambda x: -x["size"]):
            L.append(f"  {c['start']} ← {c['size']} 码 " + " ".join(m["code"] for m in c["codes"]))
            L.append(f"      台阶: {c['stages']}   ← 同 handler 不同台阶 = 台账标注需复核")
        L.append("")
    L.append("=== 多码地址簇（按码数降序）===")
    for c in multi:
        L.append(f"\n[{c['domain']}] {c['size']} 码  {c['start']}..{c['end']} (+{c['span']})")
        L.append("   码: " + " ".join(m["code"] for m in c["codes"]))
        L.append("   台阶: " + str(c["stages"]))
        if c["guards"]:
            L.append("   ★ 族专用守卫（实现一次覆盖全族）:")
            for g in c["guards"][:6]:
                L.append(f"       {g['addr']}  簇内 {g['in_cluster']}/{c['size']}  全局 fan-in {g['global_fanin']}")
        else:
            L.append("   族专用守卫: 无（交集里只有通用助手或空集）")
        if c["generic"]:
            L.append("   通用助手: " + ", ".join(f"{g['addr']}({g['global_fanin']})" for g in c["generic"][:3]))
    L.append("")
    L.append("=== 建议批次（按「一次能覆盖几码」降序，仅列含专用守卫的簇）===")
    ranked = sorted([c for c in multi if c["guards"]], key=lambda x: -x["size"])
    for i, c in enumerate(ranked, 1):
        g = c["guards"][0]
        L.append(f"  批次{i}: {c['size']} 码 [{c['domain']}] {c['start']}  "
                 f"共享守卫 {g['addr']}  → " + " ".join(m["code"] for m in c["codes"]))
    if not ranked:
        L.append("  （无）")
    return "\n".join(L)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--json", action="store_true")
    ap.add_argument("--batch", action="store_true")
    ap.add_argument("--gap", default=hex(DEFAULT_GAP))
    a = ap.parse_args()
    gap = int(a.gap, 16) if a.gap.startswith("0x") else int(a.gap)

    for p in (LEDGER, CALLGRAPH):
        if not os.path.exists(p):
            print(f"缺数据源: {p}", file=sys.stderr)
            return 2
    rows = load_ledger()
    callees, callers = load_callgraph()
    located, clusters = build(rows, callees, callers, gap)

    if a.json:
        print(json.dumps({
            "ledger_rows": len(rows), "located": len(located),
            "clusters": len(clusters), "stage_tally": stage_tally(rows),
            "cluster_detail": clusters,
        }, ensure_ascii=False, indent=2))
        return 0
    if a.batch:
        for c in [c for c in clusters if c["size"] >= 2 and c["guards"]]:
            print(f"{c['size']} 码 [{c['domain']}] {c['start']}..{c['end']} "
                  f"守卫={c['guards'][0]['addr']} :: " + " ".join(m["code"] for m in c["codes"]))
        return 0
    print(report(located, clusters, rows))
    return 0


if __name__ == "__main__":
    sys.exit(main())
