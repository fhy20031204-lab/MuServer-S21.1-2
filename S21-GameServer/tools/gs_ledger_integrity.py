#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_ledger_integrity.py —— 台账的三条**结构完整性**门（刀4：G13 / G14 / G15）。

## 为什么要有这三条门

刀1~刀3 修的是**内容**，但这三件事修完后仍会自己漂回去，因为此前**没有任何门盯着它们**：

| 门 | 治什么 | 修前实测 |
|---|---|---|
| **G13** | 同一事实**两处承载**且不一致：台账 `handler` ← 主档 `handler` | 9 个码台账写日志器 `sub_1404B48B0`，主档早已改正 |
| **G14** | 名字**没有出处**：`name` 有值但 `name_src` 空 / 为空名 / 与分级表不符 | 刀2 前 136 码全无等级字段，`Kin:*` 与二进制符号名同权引用 |
| **G15** | 台账**列序**被插入：按下标取列的消费者静默错列 | 刀2 实测：`name_src` 插在索引 3 ⇒ `_r132_aggregate.py` 的 `our_stage` 被写成 handler 地址，G9 报 12 条 |

## 判据（全部机读、可复算、不依赖 IDA）

**G13**：逐码比 `gs_coverage_ledger.tsv[handler]` 与 `gs_cg_master_rebuilt.tsv[handler]`（`-` 归一为空串）。
两表码集不一致也判红。

**G14**：① 每个有名字的码必须带等级（`name_src ∉ {"", "-", "⚠名不符"}`）；
② 分级表 `gs_name_src.tsv` 必须覆盖台账全部 136 码；③ 分级表里的 `name` 必须与台账逐码相等。
⚠ `D-不可查` **不判红**（它是"已知无出处"的登记），只统计并打印 —— 判红就成了逼人删记录。

**G15**：台账表头必须**逐列等于**基线（`BASELINE`）。任何插入/重排/改名都判红，
新增列只能**追加到末尾**；同时校验每行列数 == 表头列数（治断行/多列）。

## 用法

    python S21-GameServer/tools/gs_ledger_integrity.py --g13
    python S21-GameServer/tools/gs_ledger_integrity.py --g14
    python S21-GameServer/tools/gs_ledger_integrity.py --g15
    python S21-GameServer/tools/gs_ledger_integrity.py --all      # 三合一，人读

**退出码即门**：0 = 通过；1 = 有发现（逐条打印）。
"""
import argparse
import csv
import io
import os
import re
import sys
from collections import Counter, OrderedDict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DOCS = os.path.join(ROOT, "S21-GameServer", "docs")
LEDGER = os.path.join(DOCS, "gs_coverage_ledger.tsv")
MASTER = os.path.join(DOCS, "gs_cg_master_rebuilt.tsv")
NAME_SRC = os.path.join(DOCS, "gs_name_src.tsv")

# ★ G15 的**基线表头**（顺序即契约）。新增列**只能追加在末尾**，并在同轮把它加进本列表。
BASELINE = ["internal_code", "client_code", "name", "domain", "module", "module_name",
            "handler", "stage", "src_refs", "vectors", "evidence", "note", "name_src"]

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass


def fmt(code):
    """码值统一显示为 `0xNN`（内部键用大写去重，显示不跟着变）。"""
    c = code.strip().upper().replace("0X", "")
    try:
        return "0x%02X" % int(c, 16)
    except ValueError:
        return code


def read_rows(path):
    if not os.path.exists(path):
        return [], []
    with io.open(path, encoding="utf-8-sig", errors="replace") as fh:
        rows = [r for r in csv.reader(fh, delimiter="\t") if r and r[0].strip()
                and not r[0].startswith("#")]
    return (rows[0], rows[1:]) if rows else ([], [])


def norm_handler(v):
    v = (v or "").strip().lower()
    return "" if v in ("-", "") else v


def g13():
    """台账 handler == 主档 handler（两处承载必须一致）。"""
    lh, lrows = read_rows(LEDGER)
    mh, mrows = read_rows(MASTER)
    if not lh or not mh:
        print("G13 FAIL 读不到台账或主档")
        return 1
    li = lh.index("internal_code")
    lcode = li
    lhand = lh.index("handler")
    # 主档列：code / kind / sub_count / subs / handler / client_code
    mcode = 0
    mhand = mh.index("handler") if "handler" in mh else 4
    led = {r[lcode].strip().upper(): norm_handler(r[lhand]) for r in lrows if len(r) > lhand}
    mas = {r[mcode].strip().upper(): norm_handler(r[mhand]) for r in mrows if len(r) > mhand}
    bad = []
    for code in sorted(set(led) | set(mas)):
        if code not in led:
            bad.append((code, "(台账缺行)", mas[code]))
        elif code not in mas:
            bad.append((code, led[code], "(主档缺行)"))
        elif led[code] != mas[code]:
            bad.append((code, led[code] or "-", mas[code] or "-"))
    if bad:
        print("G13 FAIL 台账与主档 handler 不一致 %d 条：" % len(bad))
        for c, a, b in bad[:20]:
            print("    %s  台账=%-24s 主档=%s" % (fmt(c), a, b))
        if len(bad) > 20:
            print("    … 其余 %d 条略" % (len(bad) - 20))
        return 1
    print("G13 OK 台账 %d 码与主档 handler 逐码一致" % len(led))
    return 0


def g14():
    """有名字 ⇒ 必须有等级；分级表必须覆盖全码且名字逐码相等。"""
    lh, lrows = read_rows(LEDGER)
    nh, nrows = read_rows(NAME_SRC)
    if not lh or not nh:
        print("G14 FAIL 读不到台账或分级表（先跑 .ida-mcp/_l0_gen_names.py）")
        return 1
    icol, iname, isrc = lh.index("internal_code"), lh.index("name"), lh.index("name_src")
    src = {r[0].strip().upper(): (r[1].strip(), r[2].strip()) for r in nrows if len(r) >= 3}
    no_grade, name_bad, missing, grades = [], [], [], Counter()
    for r in lrows:
        code = r[icol].strip().upper()
        name = r[iname].strip()
        g = r[isrc].strip() if len(r) > isrc else ""
        grades[g] += 1
        if code not in src:
            missing.append(code)
            continue
        sname, sgrade = src[code]
        if name not in ("-", "") and g in ("", "-", "⚠名不符"):
            no_grade.append((code, name, g))
        if name not in ("-", "") and sname != name:
            name_bad.append((code, name, sname))
    if missing or no_grade or name_bad:
        if missing:
            print("G14 FAIL 分级表缺 %d 码：%s" % (len(missing), " ".join(fmt(c) for c in missing[:12])))
        if no_grade:
            print("G14 FAIL 有名字但无出处等级 %d 条：" % len(no_grade))
            for c, n, g in no_grade[:12]:
                print("    %s  name=%-40s name_src=%s" % (fmt(c), n, g or "(空)"))
        if name_bad:
            print("G14 FAIL 分级表与台账名字不符 %d 条（重跑 _l0_gen_names.py）：" % len(name_bad))
            for c, a, b in name_bad[:12]:
                print("    %s  台账=%-40s 分级表=%s" % (fmt(c), a, b))
        return 1
    print("G14 OK 名字均有出处 · 分级表覆盖 %d 码 · 分布 %s"
          % (len(src), " ".join("%s:%d" % (k, v) for k, v in sorted(grades.items()))))
    d = [c for c, (n, g) in src.items() if g == "D-不可查"]
    if d:
        print("    ⚠ D-不可查 %d 个（允许存在，但引用时不得与 A 级同权）：%s"
              % (len(d), " ".join(fmt(c) for c in sorted(d))))
    return 0


def g15():
    """表头必须逐列等于基线；列只追加不插入；每行列数自洽。"""
    if not os.path.exists(LEDGER):
        print("G15 FAIL 台账不存在")
        return 1
    with io.open(LEDGER, encoding="utf-8-sig", errors="replace") as fh:
        lines = fh.read().splitlines()
    header = lines[0].split("\t") if lines else []
    if header != BASELINE:
        print("G15 FAIL 台账表头与基线不符（列只允许**追加到末尾**）")
        print("    基线: %s" % " | ".join(BASELINE))
        print("    实际: %s" % " | ".join(header))
        if len(header) > len(BASELINE) and header[:len(BASELINE)] == BASELINE:
            print("    ⇒ 尾部多列：%s（若是有意新增，请同步更新本脚本 BASELINE）"
                  % " ".join(header[len(BASELINE):]))
        else:
            moved = [(i, BASELINE[i] if i < len(BASELINE) else "(无)",
                      header[i] if i < len(header) else "(无)")
                     for i in range(max(len(BASELINE), len(header)))
                     if (BASELINE[i] if i < len(BASELINE) else None)
                     != (header[i] if i < len(header) else None)]
            for i, a, b in moved[:6]:
                print("    第 %d 列：基线=%s 实际=%s" % (i + 1, a, b))
            print("    ⚠ 按下标取列的消费者（如 .ida-mcp/_r132_aggregate.py）会**静默错列**")
        return 1
    ragged = [(i + 1, len(ln.split("\t"))) for i, ln in enumerate(lines[1:], start=1)
              if ln.strip() and len(ln.split("\t")) != len(header)]
    if ragged:
        print("G15 FAIL 行内列数与表头不符 %d 行：%s" % (len(ragged), ragged[:6]))
        return 1
    print("G15 OK 表头 %d 列与基线逐列一致 · %d 行列数自洽" % (len(header), len(lines) - 1))
    return 0


def main():
    ap = argparse.ArgumentParser(add_help=True)
    ap.add_argument("--g13", action="store_true")
    ap.add_argument("--g14", action="store_true")
    ap.add_argument("--g15", action="store_true")
    ap.add_argument("--all", action="store_true")
    a = ap.parse_args()
    if a.all or not (a.g13 or a.g14 or a.g15):
        rc = 0
        for fn in (g13, g14, g15):
            rc |= fn()
        return rc
    rc = 0
    if a.g13:
        rc |= g13()
    if a.g14:
        rc |= g14()
    if a.g15:
        rc |= g15()
    return rc


if __name__ == "__main__":
    sys.exit(main())

