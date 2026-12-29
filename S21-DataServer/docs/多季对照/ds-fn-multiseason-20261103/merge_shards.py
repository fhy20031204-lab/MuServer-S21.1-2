# -*- coding: utf-8 -*-
"""合并多赛季 DS 逐函数分片：校验 key 完整、统计分布、生成台账片段。

用法（在本目录下）：
  python -X utf8 merge_shards.py            # 校验 + 统计 + 写 index/merged.json
  python -X utf8 merge_shards.py --ledger   # 额外把有差/证据不足渲染成 markdown 片段
"""
import io, os, re, json, glob, collections, sys

HERE = os.path.dirname(os.path.abspath(__file__))
SIDES = ("s95", "s12", "s13", "s16", "native")
ENUM = ("一致", "有差", "我们多实现", "旧季无对应", "证据不足")
RANK = {"有差": 4, "证据不足": 3, "我们多实现": 2, "一致": 1, "旧季无对应": 0}


def main():
    ledger = "--ledger" in sys.argv
    cards = {}
    for p in sorted(glob.glob(os.path.join(HERE, "cards", "DSM*.json"))):
        d = json.load(io.open(p, encoding="utf-8"))
        ks = []
        for of in d["our_files"]:
            for f in of["functions"]:
                ks.append(f["key"])
        cards[d["batch"]] = {"keys": ks, "files": [of["path"] for of in d["our_files"]]}

    merged, problems, pending = {}, [], []
    done = set()
    for p in sorted(glob.glob(os.path.join(HERE, "shards", "DSM*.json"))):
        try:
            sh = json.load(io.open(p, encoding="utf-8"))
        except Exception as e:
            problems.append("%s JSON 解析失败 %s" % (os.path.basename(p), e))
            continue
        b = sh.get("batch") or os.path.basename(p)[:-5]
        done.add(b)
        v = sh.get("verdicts", {})
        need = set(cards.get(b, {}).get("keys", []))
        got = set(v)
        miss = need - got
        extra = got - need
        if miss:
            problems.append("%s 缺 key %d 个: %s" % (b, len(miss), ", ".join(sorted(miss))[:200]))
        if extra:
            problems.append("%s 多出 key %d 个: %s" % (b, len(extra), ", ".join(sorted(extra))[:200]))
        for k, rec in v.items():
            ov = rec.get("overall")
            if ov == "待判":
                pending.append((b, k))
                continue
            if ov not in ENUM:
                problems.append("%s %s overall 非法: %r" % (b, k, ov))
            for s in SIDES:
                if s in rec and rec[s].get("verdict") not in ENUM and rec[s].get("verdict") != "待判":
                    problems.append("%s %s %s.verdict 非法: %r" % (b, k, s, rec[s].get("verdict")))
            # overall 口径复核（按本轮裁定次序：原版二进制 adjudicates，季级有差不强制升级）
            nat = rec.get("native") if isinstance(rec.get("native"), dict) else None
            natv = nat.get("verdict") if nat else None
            if natv in ENUM and RANK.get(ov, -1) < RANK[natv]:
                problems.append("%s %s overall=%s 低于 native=%s（原版裁定项不得被压掉）" % (b, k, ov, natv))
            if ov == "一致" and natv not in ("一致", "我们多实现") and any(
                    isinstance(rec.get(s), dict) and rec[s].get("verdict") == "有差"
                    for s in ("s95", "s12", "s13", "s16")):
                problems.append("%s %s 判一致但 native=%s 且存在季级有差（未由原版裁定）" % (b, k, natv))
            sea = [rec[s]["verdict"] for s in ("s95", "s12", "s13", "s16")
                   if isinstance(rec.get(s), dict) and rec[s].get("verdict") in ENUM]
            if sea and all(v == "旧季无对应" for v in sea) and natv == "旧季无对应" and ov == "一致":
                problems.append("%s %s 五侧皆无对应，overall 不应是一致" % (b, k))
            if ov == "有差" and not rec.get("severity"):
                problems.append("%s %s 有差缺 severity" % (b, k))
            if ov == "有差" and not (rec.get("todo") or "").strip():
                problems.append("%s %s 有差缺 todo" % (b, k))
            if ov == "证据不足" and not (rec.get("note") or "").strip():
                problems.append("%s %s 证据不足未说明缺什么" % (b, k))
            merged[k] = dict(rec, batch=b)
    undonew = [b for b in cards if b not in done]
    print("卡片 %d 批 / 函数 %d 条" % (len(cards), sum(len(c["keys"]) for c in cards.values())))
    print("已交分片 %d 批：%s" % (len(done), " ".join(sorted(done))))
    if undonew:
        print("未交 %d 批：%s" % (len(undonew), " ".join(undonew)))
    dist = collections.Counter(r.get("overall") for r in merged.values())
    print("合并判定 %d 条，分布：%s" % (len(merged), json.dumps(dict(dist), ensure_ascii=False)))
    per = {}
    for s in SIDES:
        per[s] = dict(collections.Counter(r[s]["verdict"] for r in merged.values()
                                          if isinstance(r.get(s), dict) and r[s].get("verdict") in ENUM))
    print("分侧分布：")
    for s in SIDES:
        print("  %-7s %s" % (s, json.dumps(per[s], ensure_ascii=False)))
    sev = collections.Counter(r.get("severity") for r in merged.values() if r.get("overall") == "有差")
    print("有差严重度：%s" % json.dumps(dict(sev), ensure_ascii=False))
    with io.open(os.path.join(HERE, "index", "merged.json"), "w", encoding="utf-8") as f:
        json.dump({"merged": merged, "per_side": per, "problems": problems, "pending": pending,
                   "undone_batches": undonew}, f, ensure_ascii=False, indent=1)
    print("待判 %d 条 / 问题 %d 条" % (len(pending), len(problems)))
    for x in problems[:40]:
        print("  !", x)
    if ledger:
        lines = ["", "## 逐函数判定明细（有差 / 证据不足）", "",
                 "| 主侧函数 | overall | 严重度 | 各侧 | 结论 | 待办 |", "|---|---|---|---|---|---|"]
        for k, r in sorted(merged.items()):
            if r.get("overall") not in ("有差", "证据不足"):
                continue
            sides = " ".join("%s=%s" % (s, r[s]["verdict"]) for s in SIDES
                             if isinstance(r.get(s), dict) and r[s].get("verdict"))
            lines.append("| %s | %s | %s | %s | %s | %s |" % (
                k.split("::", 1)[-1][:60], r.get("overall"), r.get("severity", ""),
                sides, (r.get("note") or "")[:70], (r.get("todo") or "")[:70]))
        with io.open(os.path.join(HERE, "index", "ledger_detail.md"), "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        print("已写 index/ledger_detail.md（%d 行）" % len(lines))

    # 报告就绪摘要：按文件聚合 + 分侧"季级有差"总计（季级有差 ≠ overall 有差）+ 缺陷清单
    per_file = collections.defaultdict(collections.Counter)
    season_diff_hits = collections.Counter()
    season_none_hits = collections.Counter()
    defects = []
    for k, r in merged.items():
        path = k.split("::", 1)[0]
        per_file[path][r.get("overall")] += 1
        for s in SIDES:
            v = r.get(s)
            if isinstance(v, dict):
                if v.get("verdict") == "有差":
                    season_diff_hits[s] += 1
                if v.get("verdict") == "旧季无对应":
                    season_none_hits[s] += 1
    for p in sorted(glob.glob(os.path.join(HERE, "shards", "DSM*.json"))):
        sh = json.load(io.open(p, encoding="utf-8"))
        for d in sh.get("defects", []) or []:
            defects.append(dict(d, batch=sh.get("batch")))
    md = ["## 摘要（机器生成，勿手改）", "",
          "- 已判批次：%d / %d；已判函数：%d / %d；待判：%d" % (
              len(done), len(cards), len(merged), sum(len(c["keys"]) for c in cards.values()), len(pending)),
          "- overall 分布：%s" % json.dumps(dict(dist), ensure_ascii=False),
          "- 有差严重度：%s" % json.dumps(dict(sev), ensure_ascii=False),
          "- 分侧「季级有差」计数（旧季/原版与主侧确有不一致，但 overall 可由原版裁定吸收）：%s" % json.dumps(
              dict(season_diff_hits), ensure_ascii=False),
          "- 分侧「旧季无对应」计数：%s" % json.dumps(dict(season_none_hits), ensure_ascii=False),
          "- 主侧缺陷登记：%d 条" % len(defects), "",
          "### 按文件", "", "| 主侧文件 | 一致 | 有差 | 我们多实现 | 旧季无对应 | 证据不足 | 合计 |",
          "|---|---|---|---|---|---|---|"]
    for path in sorted(per_file):
        c = per_file[path]
        md.append("| %s | %d | %d | %d | %d | %d | %d |" % (
            path.replace("S21-DataServer/src/", ""), c["一致"], c["有差"], c["我们多实现"],
            c["旧季无对应"], c["证据不足"], sum(c.values())))
    if defects:
        md += ["", "### 主侧缺陷清单", "", "| 批次 | 文件:行 | 严重度 | 标题 |", "|---|---|---|---|"]
        for d in defects:
            md.append("| %s | %s:%s | %s | %s |" % (d.get("batch"), str(d.get("file", "")).replace(
                "S21-DataServer/src/", ""), d.get("line"), d.get("severity"), d.get("title")))
    with io.open(os.path.join(HERE, "index", "summary.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(md) + "\n")
    print("已写 index/summary.md（%d 行，缺陷 %d 条）" % (len(md), len(defects)))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
