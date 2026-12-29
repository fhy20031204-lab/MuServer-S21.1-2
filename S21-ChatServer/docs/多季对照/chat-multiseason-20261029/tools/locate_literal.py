"""在 S21 伪码分片里按字符串字面量定位所属函数地址，并打印上下文片段。
用途：把"某日志/某分支到底在哪个原生函数"钉死，避免引用总账口径。
"""
import glob
import json
import re
import sys

SHARDS = r"ida_pseudo/ChatServer_pseudo/shard_*.json"


def load():
    d = {}
    for f in sorted(glob.glob(SHARDS)):
        d.update(json.load(open(f, encoding="utf-8")))
    return d


def main():
    funcs = load()
    needles = sys.argv[1:]
    for n in needles:
        print("=" * 78)
        print("NEEDLE:", n)
        found = 0
        for addr in sorted(funcs):
            body = funcs[addr]
            if n in body:
                found += 1
                for m in re.finditer(re.escape(n), body):
                    s = max(0, m.start() - 160)
                    e = min(len(body), m.end() + 120)
                    ctx = body[s:e].replace("\n", " | ")
                    print(f"  [{addr}] ...{ctx}...")
        if not found:
            print("  (no hit)")


if __name__ == "__main__":
    main()
