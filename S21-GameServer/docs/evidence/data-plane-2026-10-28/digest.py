"""从 gs_data_plane_gap.tsv 抽 §四 分域缺口摘要（避免手抄错键名）。"""
import csv
from collections import defaultdict

SRC = r"E:/MU单机/S20S21服务端逆向/S21-GameServer/docs/gs_data_plane_gap.tsv"
groups = defaultdict(list)
prio = defaultdict(list)
wired = []
fake = []
partial = []
for r in csv.DictReader(open(SRC, encoding="utf8"), delimiter="\t"):
    if r["our_state"] == "未接":
        groups[r["domain"]].append(r["key"])
    if r["gap_priority"] in ("P0", "P1") and r["our_state"] in ("未接", "②接而未消费", "部分接线"):
        prio[r["gap_priority"]].append((r["key"], r["rel_path"], r["gap_note"]))
    if r["our_state"] == "①已接":
        wired.append(r["key"])
    if r["our_state"] == "②接而未消费":
        fake.append(r["key"])
    if r["our_state"] == "部分接线":
        partial.append(r["key"])

out = []
out.append("── 未接（按域，键名）──")
for d in sorted(groups, key=lambda x: -len(groups[x])):
    ks = groups[d]
    out.append(f"{d} 未接={len(ks)}: {', '.join(ks)}")
out.append("")
out.append(f"── ①已接 {len(wired)} 键 ──")
out.append(", ".join(sorted(wired)))
out.append("")
out.append("── ②接而未消费 ──")
out.append(", ".join(sorted(fake)))
out.append("── 部分接线（缺口仍开）──")
out.append(", ".join(sorted(partial)))
out.append("")
for p in ("P0", "P1"):
    out.append(f"── {p} 施工候选 ──")
    for k, rel, n in prio[p]:
        out.append(f"  {k:<28} {rel:<52} {n}")
    out.append("")
txt = "\n".join(out) + "\n"
open(r"E:/MU单机/S20S21服务端逆向/.tmp_data_gap/domain_digest.txt", "w", encoding="utf8").write(txt)
print("ok", len(txt))
