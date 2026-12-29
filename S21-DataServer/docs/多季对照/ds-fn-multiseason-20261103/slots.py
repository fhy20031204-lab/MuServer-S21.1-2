# -*- coding: utf-8 -*-
"""并发闸门检查：判断哪些批次仍在飞行中，避免超过"最多同时 2 个"。

判据 = 分片存在且仍有 `overall == "待判"` 的条目 ⇒ 该批的 agent 还在写。
（2026-11-03 教训：早前用 "free = 2 - 已收口批数" 的反向算法误判，导致超派一个 agent。）
"""
import io, os, json, glob, sys

HERE = os.path.dirname(os.path.abspath(__file__))


def job_registry():
    """已派工**作业**清单（1 作业 = 1 个 agent，可含多张卡）。

    并发上限是对 agent 计数，不是对批次计数 —— 早前按批次算会虚报占用（一个 agent 领两卡时）。
    另外必须登记"已派工但骨架还没落盘"的作业，否则出现派了却看不见的超发窗口（本轮踩过两次）。
    """
    p = os.path.join(HERE, "cards", "_launched_jobs.json")
    if not os.path.exists(p):
        return []
    try:
        return json.load(io.open(p, encoding="utf-8"))
    except Exception:
        return []


def registry():
    out = []
    for j in job_registry():
        out.extend(j.get("batches", []))
    return out


def mark_launched(batches):
    r = set(registry()) | set(batches)
    with io.open(os.path.join(HERE, "cards", "_launched.json"), "w", encoding="utf-8") as f:
        json.dump(sorted(r), f, ensure_ascii=False, indent=1)


def shard_files():
    """门禁要同时盯生产分片与 B 轮盲复核分片，否则复核期并发上限形同不设。"""
    out = []
    for sub, pat in (("shards", "DSM*.json"), ("shards_recheck", "DSR*.json")):
        out += glob.glob(os.path.join(HERE, sub, pat))
    return sorted(out)


def _load(f):
    try:
        d = json.load(io.open(f, encoding="utf-8"))
    except Exception:
        return None
    v = d.get("verdicts", {})
    return v if isinstance(v, dict) else None


def inflight():
    out = []
    for f in shard_files():
        b = os.path.basename(f)[:-5]
        if b == "DSMBENCH":
            continue
        v = _load(f)
        if not v:
            continue
        pend = sum(1 for r in v.values() if r.get("overall") == "待判")
        if pend:
            out.append((b, pend, len(v)))
    return out


def inflight_names():
    """返回 (在飞批次名, 在飞作业数, 已收口集合)。在飞 = 分片仍有待判 ∪ 已派工但还没收口。"""
    cl = set(closed())
    names = {b for b, _p, _n in inflight()}
    jobs = 0
    for j in job_registry():
        bs = j.get("batches", [])
        open_bs = [b for b in bs if b not in cl]
        if open_bs:
            jobs += 1
            names.update(open_bs)
    return names, jobs, cl



def closed():
    out = []
    for f in shard_files():
        b = os.path.basename(f)[:-5]
        v = _load(f)
        if v and not any(r.get("overall") == "待判" for r in v.values()):
            out.append(b)
    return out


if __name__ == "__main__":
    if len(sys.argv) > 2 and sys.argv[1] == "--mark":
        mark_launched(sys.argv[2:])
        print("已登记派工：", " ".join(sys.argv[2:]))
    inf = inflight()
    names, jobs, cl = inflight_names()
    cards = [os.path.basename(p)[:-5] for p in glob.glob(os.path.join(HERE, "cards", "DSM*.json"))
             if not p.endswith("_manifest.json")]
    cards += [os.path.basename(p)[:-5] for p in glob.glob(os.path.join(HERE, "cards_recheck", "DSR*.json"))]
    todo = [c for c in sorted(cards) if c not in cl and c not in names]
    print("在飞作业 %d 个（上限 2）/ 涉及批次 %d：%s" % (jobs, len(names), " ".join(sorted(names))))
    for b, p, n in inf:
        print("   %-7s 待判 %d / %d" % (b, p, n))
    print("已收口 %d 批；未开 %d 批：%s" % (len(cl), len(todo), " ".join(todo)))
    print("余量（按作业计）：%d" % max(0, 2 - jobs))
    sys.exit(0 if jobs <= 2 else 1)
