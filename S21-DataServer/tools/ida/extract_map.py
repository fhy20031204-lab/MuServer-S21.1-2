# -*- coding: utf-8 -*-
# 正确提取: 外层 switch 体配平 + 每段内嵌 sub switch
import json, glob, re

for p in glob.glob("ds_pseudo/shard_*.json"):
    d = json.load(open(p, encoding="utf-8"))
    if "0x1400296e0" in d:
        pc = d["0x1400296e0"]
        break

def balanced(text, start):  # start 指向 '{'
    depth = 0
    for i in range(start, len(text)):
        if text[i] == "{":
            depth += 1
        elif text[i] == "}":
            depth -= 1
            if depth == 0:
                return text[start:i+1], i+1
    return text[start:], len(text)

swpos = pc.index("switch ( *(_BYTE *)(v3 + 8) )")
brace = pc.index("{", swpos)
body, _ = balanced(pc, brace)
print("外层体长:", len(body))

# 顶层 case 分割: case 必须处于 depth==1
ms = []
depth = 0
for m in re.finditer(r"case (0x[0-9A-Fa-f]+|\d+):|\{|\}", body):
    tok = m.group(0)
    if tok == "{":
        depth += 1
    elif tok == "}":
        depth -= 1
    elif depth == 1:  # 顶层 case(switch 体一层)
        ms.append((m.start(), int(m.group(1), 0)))
print("顶层 case 数:", len(ms))

mapping = {}
for k, (pos, head) in enumerate(ms):
    seg = body[pos: ms[k+1][0] if k+1 < len(ms) else len(body)]
    sm = re.search(r"switch \(\s*\*\(_BYTE \*\)\(v3 \+ (\d+)\)\s*\)", seg)
    if sm:
        suboff = int(sm.group(1))
        ib = seg.index("{", sm.start())
        inner, _ = balanced(seg, ib)
        cms = []
        d2 = 0
        for m2 in re.finditer(r"case (0x[0-9A-Fa-f]+|\d+):|\{|\}", inner):
            tok = m2.group(0)
            if tok == "{":
                d2 += 1
            elif tok == "}":
                d2 -= 1
            elif d2 == 1:
                cms.append((m2.start(), int(m2.group(1), 0)))
        for kk, (p2, sub) in enumerate(cms):
            seg2 = inner[p2: cms[kk+1][0] if kk+1 < len(cms) else len(inner)]
            calls = sorted(set(re.findall(r"(sub_[0-9A-Fa-f]+)\(", seg2[:1500])))
            if calls:
                mapping[f"{head:#04x}|{sub:#04x}"] = {"suboff": suboff, "calls": calls[:8]}
    else:
        calls = sorted(set(re.findall(r"(sub_[0-9A-Fa-f]+)\(", seg[:1500])))
        if calls:
            mapping[f"{head:#04x}|-"] = {"suboff": None, "calls": calls[:8]}

json.dump(mapping, open("ds_headmap.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
n_sub = sum(1 for v in mapping.values() if v["suboff"] is not None)
print("总:", len(mapping), "含sub:", n_sub)
subs = {k: v for k, v in mapping.items() if v["suboff"] is not None}
for k, v in list(subs.items())[:30]:
    print(k, "off", v["suboff"], "->", v["calls"][:3])
