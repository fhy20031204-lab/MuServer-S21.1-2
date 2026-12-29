#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""从 index/merged.json 直接生成 §3.5（批次待办）与 §3.5·B（证据不足）的表格行。
手抄这两张表是本报告最容易过时的地方：批次还在收口时抄一次，收口后就对不上了。
"""
import io
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
MERGED = os.path.join(HERE, "index", "merged.json")
SHARDS = os.path.join(HERE, "shards")


def text_of(v, *names):
    for n in names:
        s = (v.get(n) or "").strip()
        if s:
            return s
    return ""


def esc(s):
    return s.replace("|", "／").replace("\n", " ").strip()


def main():
    d = json.load(io.open(MERGED, encoding="utf-8-sig"))
    merged = d["merged"]
    batch_of = d.get("batch_of", {})
    if not batch_of:
        # merged 不带批次归属时，从各分片的 key 集合反查
        for name in sorted(os.listdir(SHARDS)):
            if not name.endswith(".json"):
                continue
            sd = json.load(io.open(os.path.join(SHARDS, name), encoding="utf-8-sig"))
            b = sd.get("batch", name[:-5])
            for k in sd.get("verdicts", {}):
                batch_of.setdefault(k, b)

    todos, insuff = [], []
    for key, v in merged.items():
        if v.get("overall") == "待判":
            continue
        f = key.split("/")[-1].split("::")[0]
        fn = key.split("::")[-1]
        b = batch_of.get(key, v.get("batch", "?"))
        todo = text_of(v, "todo")
        if v.get("overall") == "证据不足":
            insuff.append((b, f, fn, text_of(v, "note", "diff")))
        elif todo:
            todos.append((b, f, fn, v.get("overall", ""), todo))

    out = []
    out.append("### 3.5·B 证据不足（机器导出 %d 条）" % len(insuff))
    out.append("| 批次 | 条目 | 缺什么（note 原文） |")
    out.append("|---|---|---|")
    for b, f, fn, note in sorted(insuff):
        out.append("| %s | `%s` `%s` | %s |" % (b, f, fn, esc(note)[:260]))
    out.append("")
    out.append("### 3.5 批次待办（机器导出 %d 条，overall 非证据不足）" % len(todos))
    out.append("| 批次 | 条目 | overall | 待办 |")
    out.append("|---|---|---|---|")
    for b, f, fn, o, todo in sorted(todos):
        out.append("| %s | `%s` `%s` | %s | %s |" % (b, f, fn, o, esc(todo)[:260]))
    txt = "\n".join(out) + "\n"
    dst = os.path.join(HERE, "index", "pending_tables.md")
    with io.open(dst, "w", encoding="utf-8") as fh:
        fh.write(txt)
    print(txt)
    print("-> index/pending_tables.md（证据不足 %d、待办 %d）" % (len(insuff), len(todos)))


if __name__ == "__main__":
    main()
