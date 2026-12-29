#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""收口 §1.5 的"码族数"口径：把三个不同来源的 head 计数对齐，避免读者把
`72`（类属性正则）与总账的 `93`（运行时注册表）当成同一件事。

来源：
  1) 运行时权威：build/ds-review-20261102/final-inventory.json（`--dispatch-inventory` 产出）
  2) 我方正则·类属性：`protected override byte Head => 0xNN;`
  3) 我方正则·注册点：`Register(new Xxx(0xNN, …))` 里的**首个构造实参**

★ 关键坑（第一版就是栽在这里，把并集算成 101）：构造首参**有两种语义**——
  `CHeartbeatHandler(0x39, …)` 的 0x39 是 **head**（类本身不声明 Head 属性）；
  `CBattleCoreE7Handler(0x03, …)` 的 0x03 是 **sub**（类声明了 `Head => 0xE7`）。
  所以判据只能取"该类构造函数的第一个形参名"，不能按字面位置猜。
"""
import io
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
INV = os.path.join(ROOT, "build", "ds-review-20261102", "final-inventory.json")
SRC = os.path.join(ROOT, "S21-DataServer", "src")

PROP = re.compile(r"\bHead\s*=>\s*0[xX]([0-9A-Fa-f]{1,4})")
REG = re.compile(r"\bRegister\w*\s*\(\s*new\s+([A-Za-z0-9_]+)\s*\(\s*0[xX]([0-9A-Fa-f]{1,4})\b")
CTOR = re.compile(r"\b(?:public|internal|protected)\s+([A-Za-z0-9_]+)\s*\(\s*"
                  r"(?:this\s+)?([A-Za-z_][A-Za-z0-9_]*)\s+([A-Za-z_][A-Za-z0-9_]*)")


def read(path):
    """逐行丢掉注释行：注释里提到但**没有真注册**的 head（如已删的 0x13 死注册）不该进计数。"""
    out = []
    for enc in ("utf-8-sig", "utf-8"):
        try:
            with io.open(path, encoding=enc) as f:
                for line in f:
                    if line.lstrip().startswith("//"):
                        continue
                    out.append(line)
            return "".join(out)
        except UnicodeDecodeError:
            out = []
    return ""


def cs_files():
    for dirpath, _dirs, names in os.walk(SRC):
        for n in names:
            if n.endswith(".cs"):
                yield os.path.join(dirpath, n)


def main():
    inv = json.load(io.open(INV, encoding="utf-8-sig"))
    run_heads = {int(r["Head"]) for r in inv if r.get("Head") is not None}
    precise = sum(1 for r in inv if r.get("SubHead") is not None)

    prop, head_arg, sub_arg = set(), set(), set()
    for path in cs_files():
        for m in PROP.finditer(read(path)):
            prop.add(int(m.group(1), 16))

    # 注册点首参语义要先有全库"构造函数名 → 首形参名"字典。
    # ★ 不能按"文件里的第一个 class"取签名：CLoginChainHandlers.cs 一个文件多类，
    #   按文件取会把 CLoginNotifyHandler(0x70=head) 误判成别类的 sub 首参。
    first_param = {}
    for path in cs_files():
        for m in CTOR.finditer(read(path)):
            first_param.setdefault(m.group(1), m.group(3).lower())
    for path in cs_files():
        for cls, lit in REG.findall(read(path)):
            v = int(lit, 16)
            p = first_param.get(cls)
            if p is None:
                continue
            if "head" in p:
                head_arg.add(v)
            elif "sub" in p:
                sub_arg.add(v)

    union = prop | head_arg
    extra = union - run_heads
    missing = run_heads - union

    def hs(s):
        return " ".join("0x%02X" % v for v in sorted(s)) if s else "（空）"

    print("运行时注册表（权威）: 键 %d = 精确 %d + head通配 %d ｜ head 族 %d"
          % (len(inv), precise, len(inv) - precise, len(run_heads)))
    print("正则·类属性 Head =>        : %d 族" % len(prop))
    print("正则·注册点首参=head       : %d 族" % len(head_arg))
    print("   （其中类属性也给同值的：%d，不重复计）" % len(head_arg & prop))
    print("正则·注册点首参=sub（不计入码族）: %d 个值 —— 这正是第一版虚高的原因" % len(sub_arg))
    print("并集 = 类属性 ∪ head 构造参 : %d 族" % len(union))
    print()
    print("并集 − 运行时: %d 族  %s" % (len(extra), hs(extra)))
    print("运行时 − 并集: %d 族  %s" % (len(missing), hs(missing)))
    print()
    ok = not extra and not missing
    print("对齐结论: %s" % ("两侧完全一致 —— §1.5 的 72 只是类属性口径，权威口径是 %d" % len(run_heads)
                            if ok else "仍有差，须逐族说明"))

    out = {
        "authoritative_keys": len(inv),
        "authoritative_precise": precise,
        "authoritative_wildcard": len(inv) - precise,
        "authoritative_heads": sorted(run_heads),
        "regex_prop_heads": sorted(prop),
        "regex_head_arg_heads": sorted(head_arg),
        "regex_sub_arg_values_excluded": sorted(sub_arg),
        "union_heads": sorted(union),
        "union_minus_authoritative": sorted(extra),
        "authoritative_minus_union": sorted(missing),
        "aligned": ok,
    }
    dst = os.path.join(os.path.dirname(__file__), "index", "head_count_reconcile.json")
    with io.open(dst, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    print("-> " + os.path.relpath(dst, ROOT))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
