#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按地址/函数名/关键词抽取 GS 原版伪码函数体（供并行 agent 用）。

用法：
  gs_fn.py 0x1403eb490                 # 按地址抽（十六进制，自动补 0x）
  gs_fn.py 1403eb490 14048e280         # 多个地址
  gs_fn.py --grep illusion             # 在全部 shard 里按正文关键词找函数
  gs_fn.py --grep illusion --max 6     # 限制返回条数
  gs_fn.py --addr 0x1403eb490 --ctx 40 # 打印前 40 行
"""
import json, glob, re, sys, os

ROOT = r"E:/MU单机/S20S21服务端逆向"
SHARDS = sorted(glob.glob(os.path.join(ROOT, "ida_pseudo/GameServer_pseudo/shard_*.json")))

_cache = {}

def load_shard(path):
    if path not in _cache:
        with open(path, encoding="utf-8") as fh:
            _cache[path] = json.load(fh)
    return _cache[path]

def iter_funcs():
    for p in SHARDS:
        for k, v in load_shard(p).items():
            yield os.path.basename(p), k, (v if isinstance(v, str) else json.dumps(v, ensure_ascii=False))

def norm(a):
    a = a.strip().lower()
    if a.startswith("0x"):
        a = a[2:]
    return a.rjust(8, "0")

def by_addr(target):
    t = norm(target)
    out = []
    for shard, k, body in iter_funcs():
        if k.lower().replace("0x", "") == t or norm(k) == t:
            out.append((shard, k, body))
    return out

def by_grep(pattern, limit):
    rx = re.compile(pattern, re.I)
    out = []
    for shard, k, body in iter_funcs():
        if rx.search(body):
            out.append((shard, k, body))
            if len(out) >= limit:
                break
    return out

def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 2
    ctx = 0
    if "--ctx" in args:
        i = args.index("--ctx")
        ctx = int(args[i + 1])
        del args[i:i + 2]
    if "--max" in args:
        i = args.index("--max")
        lim = int(args[i + 1])
        del args[i:i + 2]
    else:
        lim = 8

    if args and args[0] == "--grep":
        res = by_grep(args[1], lim)
    else:
        res = []
        for a in args:
            res.extend(by_addr(a))

    if not res:
        print("未命中。地址要对 0x 前缀不敏感；或用 --grep <关键词>")
        return 1
    for shard, k, body in res:
        print("=" * 76)
        print(f"### {k}   (shard: {shard})   长度 {len(body)}")
        print("=" * 76)
        lines = body.split("\n")
        if ctx and ctx < len(lines):
            print("\n".join(lines[:ctx]))
            print(f"... （共 {len(lines)} 行，省略 {len(lines) - ctx} 行；要全文就去掉 --ctx）")
        else:
            print(body)
    return 0

if __name__ == "__main__":
    sys.exit(main())
