#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""B 轮盲复核抽样：从已判 `一致` 的生产函数里分层抽一批，**剥掉前一轮的判定与理由**，
按原卡片形状重发任务卡，让另一批 agent 从零重判，再用 score_recheck.py 对分。

为什么要这一步：本仓库上一轮审计里，`一致` 档有 8.4% 被复核改判——"一致"是最便宜也最容易
高估的一档，而它现在占了 304/354。不做盲复核，§2.2 的分布只是一个自证口径。

盲的判据：卡片里不得出现 overall / verdict / diff / note / evidence 任何前轮字段。
"""
import glob
import io
import json
import os
import random
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
RATE = float(os.environ.get("RECHECK_RATE", "0.16"))
SEED = 20261103
# 4 个作业而不是 2：单个 agent 的取证预算实测只能稳稳吃下 12~16 条（DSM15/16 用满 26 次调用
# 才判完 23 条）。盲复核一样要一手核源码，把 30 条压给一个 agent 只会退化成"读注释照着判"，
# 而盲复核的意义恰恰是独立取证。并发仍由 slots.py 卡在 2，分两波跑。
JOB_N = 4


def load(path):
    return json.load(io.open(path, encoding="utf-8-sig"))


def prior_of():
    """key → 前轮 overall（只收 一致，其余档不进盲测：它们已经带着被质疑的姿态）。"""
    out = {}
    for p in sorted(glob.glob(os.path.join(HERE, "shards", "DSM*.json"))):
        batch = os.path.basename(p)[:-5]
        vs = load(p).get("verdicts", {})
        if not isinstance(vs, dict):
            continue
        for k, v in vs.items():
            if isinstance(v, dict) and v.get("overall") == "一致":
                out[k] = batch
    return out


def main():
    prior = prior_of()
    by_batch = {}
    for k, b in prior.items():
        by_batch.setdefault(b, []).append(k)

    # 分层：每批至少 1 条（小批不被吞掉），其余按批大小比例分配
    n_target = max(JOB_N, int(round(len(prior) * RATE)))
    alloc = {b: 0 for b in by_batch}
    for b in by_batch:
        alloc[b] = 1
    left = n_target - len(alloc)
    if left > 0:
        pool = [b for b in by_batch for _ in range(len(by_batch[b]))]
        rnd = random.Random(SEED)
        for b in rnd.sample(pool, min(left, len(pool))):
            alloc[b] += 1

    picks = {}
    rnd = random.Random(SEED + 1)
    for b, n in alloc.items():
        n = min(n, len(by_batch[b]))
        picks[b] = sorted(rnd.sample(sorted(by_batch[b]), n))

    # 按原卡片形状重组：同一 our_file 的抽样函数合并，candidates/native_refs 原样带上
    cards, jobs = [], [[] for _ in range(JOB_N)]
    for b in sorted(picks):
        card = load(os.path.join(HERE, "cards", b + ".json"))
        want = set(picks[b])
        files = []
        for f in card.get("our_files", []):
            keep = [fn for fn in f.get("functions", []) if fn.get("key") in want]
            if not keep:
                continue
            g = dict(f)
            g["functions"] = keep
            g.pop("note", None)
            files.append(g)
        if not files:
            continue
        nc = {"batch": "RECHECK-" + b, "our_files": files,
              "rule": re.sub(r"\s+", " ", card.get("rule", "")),
              "function_count": sum(len(f["functions"]) for f in files),
              "blind": True}
        cards.append(nc)

    # 均衡切成 JOB_N 个作业
    cards.sort(key=lambda c: -c["function_count"])
    for i, c in enumerate(cards):
        jobs[i % JOB_N].append(c)

    dst_dir = os.path.join(HERE, "cards_recheck")
    if not os.path.isdir(dst_dir):
        os.makedirs(dst_dir)
    tot = 0
    for i, grp in enumerate(jobs):
        merged = {"batch": "DSR%02d" % (i + 1), "blind": True, "our_files": [],
                  "rule": "同 PROMPT-SPEC.md（本卡为 B 轮盲复核，前轮判定一律不可见）",
                  "function_count": 0}
        for c in grp:
            merged["our_files"].extend(c["our_files"])
            merged["function_count"] += c["function_count"]
        with io.open(os.path.join(dst_dir, "DSR%02d.json" % (i + 1)), "w", encoding="utf-8") as f:
            json.dump(merged, f, ensure_ascii=False, indent=1)
        tot += merged["function_count"]
        print("DSR%02d: %d 条 / %d 个文件组（来自 %s）"
              % (i + 1, merged["function_count"], len(merged["our_files"]),
                 " ".join(c["batch"] for c in grp)))

    with io.open(os.path.join(HERE, "index", "recheck_prior.json"), "w", encoding="utf-8") as f:
        json.dump({k: {"batch": b, "prior_overall": "一致"} for k, b in prior.items()},
                  f, ensure_ascii=False, indent=1)

    # 盲性自检：卡片序列化后不得出现前轮判定字样
    blob = "".join(io.open(os.path.join(dst_dir, "DSR%02d.json" % (i + 1)), encoding="utf-8").read()
                   for i in range(JOB_N))
    leaks = [t for t in ("\"overall\"", "\"verdict\"", "\"diff\"", "\"note\": \"按", "\"evidence\"")
             if t in blob]
    print("抽样 %d / %d 条 一致（%.1f%%），分层覆盖 %d 批" %
          (tot, len(prior), 100.0 * tot / max(1, len(prior)), len([b for b in alloc if picks[b]])))
    print("盲性自检: %s" % ("通过（无前轮字段泄漏）" if not leaks else "★泄漏 " + " ".join(leaks)))
    return 1 if leaks else 0


if __name__ == "__main__":
    sys.exit(main())
