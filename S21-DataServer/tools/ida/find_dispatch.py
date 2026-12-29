# -*- coding: utf-8 -*-
# 在全量伪代码里找包分发器: case 值多且 <= 0xFF 的 switch 函数
import json, glob, re
from collections import Counter

cands = []
for p in glob.glob("ds_pseudo/shard_*.json"):
    d = json.load(open(p, encoding="utf-8"))
    for ea, pc in d.items():
        if not pc:
            continue
        n = pc.count("case ")
        if n < 6:
            continue
        vals = sorted({int(c) for c in re.findall(r"case (\d+):", pc)})
        if len(vals) >= 6 and max(vals) <= 0xFF:
            cands.append((len(vals), ea, vals[:40]))

cands.sort(reverse=True)
for n, ea, vals in cands[:20]:
    print(n, ea, vals)
json.dump(cands, open("ds_dispatch_cands.json", "w"), indent=1)
print("OK", len(cands))
