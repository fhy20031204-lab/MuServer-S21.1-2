#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""B 轮盲复核对分：`shards_recheck/DSR*.json` vs `index/recheck_prior.json`（前轮 overall）。

抽样时前轮一律是 `一致`，所以"不一致"就是复核把它从 `一致` 改走了 ⇒ 直接给出改判率。
改判率若显著高于历史 8.4%，说明 §2.2 的 `一致` 档需要按同法扩样重判。
"""
import glob
import io
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ENUM = ("一致", "有差", "我们多实现", "旧季无对应", "证据不足", "待判")


def load(p):
    return json.load(io.open(p, encoding="utf-8-sig"))


def main():
    prior = load(os.path.join(HERE, "index", "recheck_prior.json"))
    cards = {}
    for p in sorted(glob.glob(os.path.join(HERE, "cards_recheck", "DSR*.json"))):
        c = load(p)
        for f in c.get("our_files", []):
            for fn in f.get("functions", []):
                cards[fn["key"]] = c["batch"]

    rows, pending, bad_enum = [], [], []
    for p in sorted(glob.glob(os.path.join(HERE, "shards_recheck", "DSR*.json"))):
        d = load(p)
        b = d.get("batch", os.path.basename(p)[:-5])
        for k, v in d.get("verdicts", {}).items():
            o = v.get("overall")
            if o not in ENUM:
                bad_enum.append((b, k, o))
            if o == "待判" or o is None:
                pending.append((b, k))
                continue
            pr = prior.get(k, {}).get("prior_overall")
            rows.append((b, k, pr, o, (v.get("severity") or ""),
                         (v.get("note") or "")[:150]))

    sampled = len(cards)
    scored = len(rows)
    flips = [r for r in rows if r[2] and r[3] != r[2]]
    agree = scored - len(flips)

    print("复核卡共 %d 条 key；已回判 %d；仍在飞 %d（骨架未收口）" %
          (sampled, scored, len(pending) + sampled - scored))
    if pending:
        print("   待判：%s" % " ".join("%s/%s" % (b, k.split("::")[-1]) for b, k in pending))
    if bad_enum:
        print("   ★枚举非法 %d 条：%s" % (len(bad_enum), bad_enum[:3]))
    print()
    if scored:
        print("前轮全为 `一致` ⇒ 改判率 = %d / %d = %.1f%%（历史 B 轮 8.4%%）"
              % (len(flips), scored, 100.0 * len(flips) / scored))
        print("一致率   = %d / %d = %.1f%%" % (agree, scored, 100.0 * agree / scored))
    from collections import Counter
    print("改判去向：", json.dumps(dict(Counter(r[3] for r in flips)), ensure_ascii=False))
    print()
    print("| 复核批 | 条目 | 前轮 | 复核 | 级别 | 复核依据摘要 |")
    print("|---|---|---|---|---|---|")
    for b, k, pr, o, sev, note in sorted(flips):
        f = k.split("/")[-1].split("::")[0]
        fn = k.split("::")[-1]
        print("| %s | `%s` `%s` | %s | **%s** | %s | %s |"
              % (b, f, fn, pr, o, sev, note.replace("\n", " ")))

    dst = os.path.join(HERE, "index", "recheck_score.json")
    with io.open(dst, "w", encoding="utf-8") as fh:
        json.dump({"carded": sampled, "scored": scored, "flips": len(flips),
                   "agree_rate": round(agree / scored, 4) if scored else None,
                   "flip_rate": round(len(flips) / scored, 4) if scored else None,
                   "pending": ["%s/%s" % (b, k) for b, k in pending],
                   "rows": [{"batch": b, "key": k, "prior": pr, "recheck": o,
                             "severity": sev} for b, k, pr, o, sev, _n in rows]},
                  fh, ensure_ascii=False, indent=1)
    print("\n-> index/recheck_score.json")
    return 1 if bad_enum else 0


if __name__ == "__main__":
    sys.exit(main())
