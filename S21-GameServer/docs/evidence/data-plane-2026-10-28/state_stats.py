# -*- coding: utf-8 -*-
"""三段链现值直出（2026-10-29 复核轮立）。

判据 = 直接读机读件 `docs/gs_data_plane_gap.tsv` 的 `our_state` 列，
按 §13.1 的口径分桶：①已接 / ②接而未消费 / 未接 = 原版分母 193；
`原版亦无件(静默)` / `原版槽无消费者` / `GS不读(客户端/CS件)` 三类属 §一 阶梯的剔除项，不进分母。

★ 为什么需要它：登记册 §一/§〇 的 26/2/165 是**一次性人工判定**，代码在涨而它不会自己动
⇒ 本工具把「账面 vs 代码」的差变成一条现跑命令。

⚠ 本工具只复算 TSV **登记的**状态，不判定状态本身。判定的证据要求（生产者必须落在
生产路径、不能是 SelfTest/台架）见 GS缺口总账 §七 的方法论教训。

用法：python S21-GameServer/docs/evidence/data-plane-2026-10-28/state_stats.py
"""
import collections
import csv
import io
import os

HERE = os.path.dirname(os.path.abspath(__file__))
TSV = os.path.normpath(os.path.join(HERE, "..", "..", "gs_data_plane_gap.tsv"))

CONNECTED = "①已接"
LOADED_ONLY = "②接而未消费"
MISSING = "未接"
DENOM = (CONNECTED, LOADED_ONLY, MISSING)


def main():
    with io.open(TSV, encoding="utf-8", newline="") as handle:
        rows = list(csv.DictReader(handle, delimiter="\t"))

    by_state = collections.Counter(row["our_state"] for row in rows)
    denom = [row for row in rows if row["our_state"] in DENOM]

    print("tsv=%s rows=%d" % (os.path.relpath(TSV, os.getcwd()), len(rows)))
    print("denominator(193 group)=%d" % len(denom))
    print("  %s=%d  %s=%d  %s=%d" % (
        CONNECTED, by_state[CONNECTED],
        LOADED_ONLY, by_state[LOADED_ONLY],
        MISSING, by_state[MISSING]))
    print("excluded from denominator:")
    for state, count in sorted(by_state.items(), key=lambda kv: kv[0]):
        if state not in DENOM:
            print("  %s=%d" % (state, count))

    print("by domain:")
    stats = collections.defaultdict(collections.Counter)
    for row in denom:
        stats[row["domain"]][row["our_state"]] += 1
    for domain in sorted(stats, key=lambda d: (-sum(stats[d].values()), d)):
        c = stats[domain]
        print("  %-14s 分母=%-3d ①=%-3d ②=%-3d 未接=%-3d" % (
            domain, sum(c.values()), c[CONNECTED], c[LOADED_ONLY], c[MISSING]))


if __name__ == "__main__":
    main()
