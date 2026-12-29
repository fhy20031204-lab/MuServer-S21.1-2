# -*- coding: utf-8 -*-
"""批次状态一览：每批已判/待判/缺陷，以及总覆盖。"""
import io, os, json, glob

HERE = os.path.dirname(os.path.abspath(__file__))
rows = []
for f in sorted(glob.glob(os.path.join(HERE, "shards", "DSM*.json"))):
    d = json.load(io.open(f, encoding="utf-8"))
    v = d.get("verdicts", {})
    pend = sum(1 for r in v.values() if r.get("overall") == "待判")
    dif = sum(1 for r in v.values() if r.get("overall") == "有差")
    rows.append((os.path.basename(f)[:-5], len(v), pend, dif, len(d.get("defects") or [])))
cards = glob.glob(os.path.join(HERE, "cards", "DSM*.json"))
total = sum(len(json.load(io.open(c, encoding="utf-8"))["our_files"][i]["functions"])
            for c in cards for i in range(len(json.load(io.open(c, encoding="utf-8"))["our_files"])))
done = {r[0] for r in rows if r[2] == 0}
print("%-10s %6s %6s %6s %7s" % ("batch", "n", "待判", "有差", "缺陷"))
for b, n, p, dd, df in rows:
    print("%-10s %6d %6d %6d %7d" % (b, n, p, dd, df))
print("已交 %d 批（其中收口 %d）；卡片 %d 张；宇宙 %d 条" % (len(rows), len(done), len(cards), total))
