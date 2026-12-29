# -*- coding: utf-8 -*-
"""打印某函数的逻辑骨架：条件/调用/常量/字符串/赋值关键行（带行号）。"""
import os, re, sys

W = r"E:\MU单机\S20S21服务端逆向"
OUT = os.path.join(W, "_audit_20261105_gs_pseudo_read", "pseudo")
addr = int(sys.argv[1], 16)
path = os.path.join(OUT, "0x%X.c" % addr)
lines = open(path, encoding="utf-8").read().splitlines()

KEY = re.compile(r"(sub_[0-9A-Fa-f]{6,}|\bif\s*\(|\bswitch\s*\(|\bcase\s|return|memcpy|memset|strcmp|strncmp|"
                 r"send|Send|0x[0-9A-Fa-f]{3,}|SQL|EXEC|WZ_|\bfor\s*\(|\bwhile\s*\(|\bdo\b|goto )")
for i, l in enumerate(lines, 1):
    if i <= 3 or KEY.search(l):
        print("%5d  %s" % (i, l.rstrip()))