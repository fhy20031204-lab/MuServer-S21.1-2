#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按关键词在 gs_map_*.jsonl 的 strings / name 里定位函数簇（供并行 agent 用）。"""
import json, sys, glob, re

PARTS = sorted(glob.glob(r"E:/MU单机/S20S21服务端逆向/_伪码索引/parts/gs_map_[A-F].jsonl"))

def load():
    for p in PARTS:
        with open(p, encoding="utf-8") as fh:
            for ln in fh:
                ln = ln.strip()
                if not ln:
                    continue
                try:
                    yield json.loads(ln)
                except Exception:
                    pass

def main():
    kws = [k.lower() for k in sys.argv[1:]]
    if not kws:
        print("usage: gs_kw.py <kw1> [kw2 ...]")
        return 2
    hits = []
    for r in load():
        name = (r.get("name") or "").lower()
        strs = [s.lower() for s in (r.get("strings") or [])]
        blob = " ".join(strs)
        for k in kws:
            if k in name:
                hits.append((r["addr"], r.get("name"), r.get("lines"), r.get("shard"), r.get("src"),
                             "name", k, 0, 0))
            elif k in blob:
                # 找具体命中串
                matched = [s for s in strs if k in s]
                hits.append((r["addr"], r.get("name"), r.get("lines"), r.get("shard"), r.get("src"),
                             "strings", k, len(matched), matched[0][:90]))
    # 去重（同一 addr 保留信息最多的一条）
    best = {}
    for h in hits:
        a = h[0]
        if a not in best or (h[7] or 0) > (best[a][7] or 0):
            best[a] = h
    out = sorted(best.values(), key=lambda x: -(x[2] or 0))
    print(f"命中 {len(out)} 个函数（关键词: {', '.join(kws)}）\n")
    print(f"{'addr':<12}{'name':<22}{'lines':>6}  {'命中':<9}{'n':>3}  shard")
    for h in out[:120]:
        print(f"{h[0]:<12}{str(h[1]):<22}{str(h[2]):>6}  {h[5]:<9}{h[7]:>3}  {h[3]}")
    if out:
        print("\n--- 逐条明细 ---")
        for h in out[:40]:
            print(f"{h[0]} {h[1]} lines={h[2]} shard={h[3]}")
            print(f"    src={h[4]}  命中示例={h[8]}")
    return 0

if __name__ == "__main__":
    sys.exit(main())
