#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""步骤 B / 共两步：对 `ds21_strings.json` 里的地址逐个解 xref，得到 **S21 口径**的
"函数 → 字符串"映射，供 `semantic_reconcile.py` 做子系统归属。

本脚本必须用 IDA 的无头模式跑（它 import idautils / ida_funcs）：

    $env:IDADIR = 'D:\\ida93sp2'          # ⚠ 必须指向纯 ASCII 路径那份安装
    & 'D:\\ida93sp2\\idat.exe' -A `
        -S"<repo>\\S21-DataServer\\tools\\gen_s21_corpus_xref.py" `
        -L"<log>" 'D:\\ida93sp2\\test_ds.i64'

前置：先跑 `gen_s21_corpus_scan.py` 产出 `ds21_strings.json`。
输出：`reverse-artifacts/analysis_outputs/ds21_function_strings.json`

注：IDADIR 指到桌面上那份含中文的副本会报
"directory it references does not exist or contains a broken or incomplete installation"
—— 详见实装总结第五节注意事项 5。
"""

import json
import os

import ida_auto
import ida_funcs
import idautils
import idc

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUTDIR = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs")
SRC = os.path.join(OUTDIR, "ds21_strings.json")
DST = os.path.join(OUTDIR, "ds21_function_strings.json")

ida_auto.auto_wait()

items = json.load(open(SRC, encoding="utf-8"))
func_strs, no_xref = {}, 0
for d in items:
    va = int(d["va"])
    hit = False
    for xr in idautils.XrefsTo(va, 0):
        f = ida_funcs.get_func(xr.frm)
        if not f:
            continue
        func_strs.setdefault(f.start_ea, [])
        if va not in func_strs[f.start_ea]:
            func_strs[f.start_ea].append(va)
        hit = True
    if not hit:
        no_xref += 1

with open(DST, "w", encoding="utf-8", newline="\n") as f:
    json.dump({str(k): sorted(v) for k, v in func_strs.items()}, f, ensure_ascii=False)

print(f"[步骤 B] 串 {len(items)} 条 -> 有串的函数 {len(func_strs)} 个，无 xref {no_xref} 条")
print(f"[步骤 B] 输出 {os.path.relpath(DST, ROOT)}")
idc.qexit(0)
