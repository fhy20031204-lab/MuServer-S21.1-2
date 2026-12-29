#!/usr/bin/env python3
"""CS 对照取伪码工具（只读）。

用法：
  python cs_fn.py list [--max-addr 0x140100000]   列出业务层函数（addr / 行数 / 首行摘要）
  python cs_fn.py <addr> [--ctx N]                 打印某函数伪码（--ctx 附带调用者/被调用者摘要）
  python cs_fn.py --grep <pattern> [--max N]       全文正则搜（含函数体），打印 addr:行
  python cs_fn.py --str <substr>                   只搜字符串字面量（引号内）
  python cs_fn.py --calls <addr>                   列出该函数的直接 callee（sub_* 去重）
  python cs_fn.py --callers <addr>                 列出直接调用者
  python cs_fn.py --blob <addr>                    若 .ida-mcp/_cs/<addr>.c 存在则打印该抽取件

地址可写 0x1400013F0 / 1400013F0 / 0x1400013f0（大小写不敏感）。
"""
import json
import glob
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
SHARDS = sorted(glob.glob(os.path.join(ROOT, "ida_pseudo", "ConnectServer_pseudo", "shard_*.json")))
IDA_CS = os.path.join(ROOT, ".ida-mcp", "_cs")

FUNCS = {}
for f in SHARDS:
    with open(f, encoding="utf-8") as fh:
        d = json.load(fh)
    for k, v in d.items():
        FUNCS[int(k, 16)] = v


def norm_addr(text):
    t = text.strip().lower()
    if t.startswith("0x"):
        t = t[2:]
    return int(t, 16)


def fmt(a):
    return "0x%08X" % a


def body_lines(a):
    return FUNCS[a].split("\n")


def cmd_list(max_addr):
    limit = norm_addr(max_addr) if max_addr else 0x140100000
    addrs = sorted(a for a in FUNCS if a < limit)
    print("# %d functions below %s (of %d total)" % (len(addrs), fmt(limit), len(FUNCS)))
    for a in addrs:
        lines = body_lines(a)
        sig = lines[0][:90] if lines else ""
        print("%s %4d %s" % (fmt(a), len(lines), sig))


def cmd_show(addr, ctx):
    if addr not in FUNCS:
        print("not found: %s" % fmt(addr))
        near = sorted(FUNCS)[:5]
        print("hint: keys look like %s" % ", ".join(fmt(x) for x in near))
        return
    print("=== %s (%d lines) ===" % (fmt(addr), len(body_lines(addr))))
    print(FUNCS[addr])
    if ctx:
        callees = unique_callees(addr)
        callers = direct_callers(addr)
        print("--- callees (%d) ---" % len(callees))
        print(" ".join(fmt(c) for c in callees))
        print("--- callers (%d) ---" % len(callers))
        print(" ".join(fmt(c) for c in callers))


CALLEE_RE = re.compile(r"sub_[0-9A-Fa-f]+")


def unique_callees(addr):
    out = []
    for m in CALLEE_RE.findall(FUNCS[addr]):
        c = int(m[4:], 16)
        if c != addr and c not in out:
            out.append(c)
    return out


def direct_callers(addr):
    tag = "sub_%X" % addr
    tag_l = "sub_%x" % addr
    out = []
    for a, body in FUNCS.items():
        if a == addr:
            continue
        if tag in body or tag_l in body:
            out.append(a)
    return sorted(out)


def cmd_calls(addr):
    for c in unique_callees(addr):
        print(fmt(c))


def cmd_callers(addr):
    for c in direct_callers(addr):
        print(fmt(c))


def cmd_grep(pattern, maxn, strings_only):
    rx = re.compile(pattern)
    hits = 0
    for a in sorted(FUNCS):
        for i, line in enumerate(FUNCS[a].split("\n")):
            if strings_only:
                # 只匹配字符串字面量内容
                for m in re.finditer(r'"((?:[^"\\]|\\.)*)"', line):
                    if rx.search(m.group(1)):
                        print("%s:%d %s" % (fmt(a), i, line.strip()[:160]))
                        hits += 1
                        break
            else:
                if rx.search(line):
                    print("%s:%d %s" % (fmt(a), i, line.strip()[:160]))
                    hits += 1
            if hits >= maxn:
                return
    print("# %d hits" % hits)


def cmd_blob(addr):
    for name in ("0x%08X.c" % addr, "0x%08x.c" % addr):
        p = os.path.join(IDA_CS, name)
        if os.path.exists(p):
            print("=== %s ===" % p)
            with open(p, encoding="utf-8", errors="replace") as fh:
                print(fh.read())
            return
    print("no blob for %s; available:" % fmt(addr))
    for f in sorted(os.listdir(IDA_CS)):
        if f.endswith(".c"):
            print("  " + f)


def main():
    args = sys.argv[1:]
    if not args or args[0] in ("-h", "--help"):
        print(__doc__)
        return
    if args[0] == "list":
        cmd_list(args[1] if len(args) > 1 else None)
        return
    if args[0] == "--grep":
        maxn = 200
        rest = args[1:]
        if "--max" in rest:
            i = rest.index("--max")
            maxn = int(rest[i + 1])
            rest = rest[:i] + rest[i + 2:]
        cmd_grep(rest[0], maxn, strings_only=False)
        return
    if args[0] == "--str":
        maxn = 200
        rest = args[1:]
        if "--max" in rest:
            i = rest.index("--max")
            maxn = int(rest[i + 1])
            rest = rest[:i] + rest[i + 2:]
        cmd_grep(rest[0], maxn, strings_only=True)
        return
    if args[0] == "--calls":
        cmd_calls(norm_addr(args[1]))
        return
    if args[0] == "--callers":
        cmd_callers(norm_addr(args[1]))
        return
    if args[0] == "--blob":
        cmd_blob(norm_addr(args[1]))
        return
    addr = norm_addr(args[0])
    ctx = "--ctx" in args
    cmd_show(addr, ctx)


if __name__ == "__main__":
    main()
