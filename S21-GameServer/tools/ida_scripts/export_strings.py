# -*- coding: utf-8 -*-
"""gs_ida 载荷：全量字符串字面量 + 引用函数（≤4 个/串）。

PARAMS:
  out  (str)  结果 JSON 路径
输出:
  {ok, image_base, input, nfuncs, nstrings, strings: [[text, ea, [fn...]], ...]}
口径:
  · 先 auto_wait() —— 不等全量分析，函数数与 xref 都是半成品（2026-10-17 实测：8,179 vs 19,531）。
  · 字符串取 IDA 认定的字面量（idautils.Strings），不是裸字节扫描 —— 后者噪声大 10 倍。
"""
import json
import traceback

import idaapi
import idautils
import ida_funcs

out = {"ok": False}
try:
    idaapi.auto_wait()
    rows = []
    for s in idautils.Strings():
        try:
            txt = str(s)
        except Exception:
            continue
        if not txt or len(txt) < 4:
            continue
        fns = []
        try:
            for x in idautils.XrefsTo(s.ea):
                f = ida_funcs.get_func(x.frm)
                if f:
                    fns.append(hex(f.start_ea))
                if len(fns) >= 4:
                    break
        except Exception:
            pass
        rows.append([txt, hex(s.ea), fns])
    out.update(
        ok=True,
        image_base=hex(idaapi.get_imagebase()),
        input=idaapi.get_input_file_path(),
        nfuncs=idaapi.get_func_qty(),
        nstrings=len(rows),
        strings=rows,
    )
except Exception:
    out["err"] = traceback.format_exc()

path = PARAMS["out"]
with open(path, "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False)
print("WROTE", path, "ok=", out.get("ok"), "strings=", out.get("nstrings"), "funcs=", out.get("nfuncs"))
