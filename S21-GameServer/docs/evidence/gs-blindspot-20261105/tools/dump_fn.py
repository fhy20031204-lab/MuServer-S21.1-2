# -*- coding: utf-8 -*-
"""把指定地址的伪码落盘到 _audit.../pseudo/<addr>.c，并打印统计。"""
import os, json, glob, re, sys

W = r"E:\MU单机\S20S21服务端逆向"
OUT = os.path.join(W, "_audit_20261105_gs_pseudo_read", "pseudo")
os.makedirs(OUT, exist_ok=True)
targets = [int(x, 16) for x in sys.argv[1:]]

code = {}
for p in glob.glob(os.path.join(W, r"ida_pseudo\GameServer_pseudo\shard_*.json")):
    j = json.load(open(p, encoding="utf-8"))
    for k, v in j.items():
        a = int(k, 16)
        if a in targets:
            code[a] = (os.path.basename(p), v)

for a in targets:
    shard, s = code.get(a, ("?", ""))
    path = os.path.join(OUT, "0x%X.c" % a)
    open(path, "w", encoding="utf-8").write("// shard: %s\n" % shard + s)
    calls = sorted(set(re.findall(r"sub_([0-9A-Fa-f]{6,10})\(", s)))
    consts = sorted(set(re.findall(r"\b0x[0-9A-Fa-f]{4,8}\b", s)))
    strings = re.findall(r'"([^"\n]{3,90})"', s)
    print("0x%X %s lines=%d chars=%d calls=%d consts=%d strings=%d" % (
        a, shard, s.count("\n") + 1, len(s), len(calls), len(consts), len(strings)))
    print("  big-consts:", [c for c in consts if len(c) >= 7][:20])