#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""相对链接核：`_功能面对照` 被按六模块重组后，跨夹引用的相对路径会成片失效
（`build/` → `data/`、同层引用变跨层）。肉眼扫不出"少了一层 ../"，所以脚本解析。

只查现行文档，跳过历史快照：`.workbuddy/`、`*/before/*`、`build/*consolidation*`。
"""
import io
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
SCAN = ["_功能面对照", "_三季逐函数对比", "_函数对照表", "S21-DataServer/docs"]
LINK = re.compile(r"\[[^\]]*\]\(([^)\s]+)\)")
SKIP_SEG = (".workbuddy", os.path.join("build", "chat-doc-consolidation"),
            os.path.join("build", "connect-doc-consolidation"),
            os.path.join("build", "ds-doc-consolidation"), "\\before\\", "/before/")


def skip(path):
    return any(s in path.replace("/", os.sep) for s in SKIP_SEG)


def main():
    broken = []
    total = 0
    for top in SCAN:
        base = os.path.join(ROOT, top)
        if not os.path.isdir(base):
            print("★ 目录不存在，跳过：%s" % top)
            continue
        for dirpath, _d, names in os.walk(base):
            if skip(dirpath):
                continue
            for n in names:
                if not n.endswith(".md"):
                    continue
                p = os.path.join(dirpath, n)
                if skip(p):
                    continue
                try:
                    t = io.open(p, encoding="utf-8-sig", errors="replace").read()
                except Exception:
                    continue
                for m in LINK.finditer(t):
                    tgt = m.group(1)
                    if tgt.startswith(("http", "mailto:", "#", "file://")):
                        continue
                    # 正文里的 `[x](+296)`、`(u8)` 这类不是链接：不含 / 且无扩展名 ⇒ 跳过
                    body = tgt.split("#")[0]
                    if "/" not in body and not os.path.splitext(body)[1]:
                        continue
                    total += 1
                    tgt = tgt.replace("/", os.sep).split("#")[0]
                    if not tgt:
                        total -= 1
                        continue
                    resolved = tgt if os.path.isabs(tgt) else os.path.normpath(
                        os.path.join(os.path.dirname(p), tgt))
                    if not os.path.exists(resolved):
                        broken.append((os.path.relpath(p, ROOT), m.group(1),
                                       os.path.relpath(resolved, ROOT)))

    print("解析相对链接 %d 条，失效 %d 条" % (total, len(broken)))
    seen = set()
    for src, link, miss in broken:
        if (src, link) in seen:
            continue
        seen.add((src, link))
        print("  %-58s ](%s)  →  缺 %s" % (src, link, miss))
    return 0 if not broken else 1


if __name__ == "__main__":
    sys.exit(main())
