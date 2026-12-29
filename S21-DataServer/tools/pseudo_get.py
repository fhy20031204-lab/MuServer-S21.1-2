#!/usr/bin/env python3
"""S21 DataServer 伪码检索助手（ida_pseudo/ds_pseudo/shard_*.json 全量 6472 函数）。

用法（在仓库根目录运行）：
  python S21-DataServer/tools/pseudo_get.py 0x140042ED0
      打印该地址的函数体（带行号，便于引用 ds_all_functions.c 式锚点）。
  python S21-DataServer/tools/pseudo_get.py --find "WZ_GuildCreate"
      列出所有包含该字面串的函数地址 + 首行签名 + 命中行。
  python S21-DataServer/tools/pseudo_get.py --find "WZ_GuildCreate" --ctx 3
      命中行上下各 3 行上下文。
  python S21-DataServer/tools/pseudo_get.py --list 0xE0
      按 ds_dispatcher_profile.tsv 列出该 head 的叶子（sub 列表）。
  python S21-DataServer/tools/pseudo_get.py 0x140042ED0 --grep "case 0x"
      只打印函数体内匹配正则的行。

约定：地址大小写不敏感，可省略 0x 前缀。
"""
import glob
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SHARDS = os.path.join(ROOT, "ida_pseudo", "ds_pseudo", "shard_*.json")
PROFILE = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_dispatcher_profile.tsv")

_cache = None


def load():
    global _cache
    if _cache is None:
        _cache = {}
        for f in sorted(glob.glob(SHARDS)):
            with open(f, encoding="utf-8") as fh:
                _cache[f] = json.load(fh)
    return _cache


def norm(addr):
    a = addr.lower()
    if not a.startswith("0x"):
        a = "0x" + a.lstrip("0") if a.strip("0") else "0x0"
        a = "0x" + addr.lstrip("0xX").lower().rjust(9, "0")
        a = "0x" + a[2:].lstrip("0").rjust(1, "0")
    return a


def find_fn(addr):
    key = "0x" + addr.lower().replace("0x", "").lstrip("0")
    for f, d in load().items():
        for k, v in d.items():
            if ("0x" + k.lower().replace("0x", "").lstrip("0")) == key:
                return f, k, v
    return None, None, None


def cmd_get(addr, grep):
    f, k, code = find_fn(addr)
    if code is None:
        print("not found: %s" % addr)
        return 1
    print("// %s  (%s)" % (k, os.path.basename(f)))
    lines = code.splitlines()
    if grep:
        rx = re.compile(grep)
        for i, line in enumerate(lines, 1):
            if rx.search(line):
                print("%5d: %s" % (i, line))
        return 0
    for i, line in enumerate(lines, 1):
        print("%5d: %s" % (i, line))
    return 0


def cmd_find(needle, ctx):
    hits = 0
    for f, d in load().items():
        for k, code in d.items():
            if needle not in code:
                continue
            lines = code.splitlines()
            hit_lines = [i for i, l in enumerate(lines) if needle in l]
            print("=== %s  (%s)  hits=%d" % (k, os.path.basename(f), len(hit_lines)))
            if lines:
                print("    sig: %s" % lines[0].strip())
            for i in hit_lines[:20]:
                lo, hi = max(0, i - ctx), min(len(lines), i + ctx + 1)
                for j in range(lo, hi):
                    mark = ">>" if j == i else "  "
                    print("   %s%5d: %s" % (mark, j + 1, lines[j]))
                if ctx:
                    print("   ---")
            hits += 1
    print("// functions matching %r: %d" % (needle, hits))
    return 0 if hits else 1


def cmd_list(head):
    h = head.lower().replace("0x", "")
    if not os.path.exists(PROFILE):
        print("profile missing")
        return 1
    with open(PROFILE, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            if not line.strip():
                continue
            cols = line.rstrip("\n").split("\t")
            if cols and cols[0].lower().replace("0x", "") == h:
                print(line.rstrip("\n"))
    return 0


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    if argv[0] == "--find":
        ctx = 0
        if "--ctx" in argv:
            ctx = int(argv[argv.index("--ctx") + 1])
        return cmd_find(argv[1], ctx)
    if argv[0] == "--list":
        return cmd_list(argv[1])
    grep = None
    if "--grep" in argv:
        grep = argv[argv.index("--grep") + 1]
    return cmd_get(argv[0], grep)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
