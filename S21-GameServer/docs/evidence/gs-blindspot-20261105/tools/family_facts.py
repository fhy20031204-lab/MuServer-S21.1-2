# -*- coding: utf-8 -*-
"""翅膀/合成族：从骨架里抽可比对的常量与调用（不做全文阅读）。"""
import os, re, sys

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pseudo")
FILES = sys.argv[1:]

def facts(path):
    s = open(path, encoding="utf-8").read()
    lines = s.splitlines()
    gate = []
    rates = set()
    costs = set()
    sends = []
    items = set()
    strings = []
    for i, l in enumerate(lines, 1):
        if re.search(r"\+ 6\)\s*[!=]=|WORD \*\)\(.*\+ 6\)", l):
            gate.append((i, l.strip()[:120]))
        for m in re.finditer(r"dword_1444D4[0-9A-F]{3}", l):
            rates.add(m.group(0))
        for m in re.finditer(r"\b(10000000|15000000|20000000|1000000)\b", l):
            costs.add(m.group(1))
        if "sub_14048E280" in l:
            sends.append((i, l.strip()[:100]))
        for m in re.finditer(r"(?:!=|==|>=|<=|>|<)\s*(\d{4,5})\b", l):
            n = int(m.group(1))
            if 1000 <= n <= 12000:
                items.add(n)
        for m in re.finditer(r'"([^"\n]{3,90})"', l):
            if m.group(1) not in strings:
                strings.append(m.group(1))
    return dict(gate=gate, rates=sorted(rates), costs=sorted(costs), sends=sends,
                items=sorted(items), strings=strings[:6])

for f in FILES:
    p = os.path.join(P, f)
    d = facts(p)
    print("=" * 70)
    print(f)
    print(" gate:", d["gate"][:4])
    print(" rate tables:", d["rates"])
    print(" cost bases:", d["costs"])
    print(" item codes:", d["items"])
    print(" sends:", d["sends"][-2:])
    print(" strings:", d["strings"])