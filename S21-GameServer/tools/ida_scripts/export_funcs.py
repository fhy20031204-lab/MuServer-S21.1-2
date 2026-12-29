# -*- coding: utf-8 -*-
"""gs_ida 载荷：函数清单（地址 / 名字 / 大小 / 段）。

PARAMS:
  out  (str)  结果 JSON 路径
输出:
  {ok, image_base, input, nfuncs, funcs: [[ea, name, size, seg], ...]}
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
    for ea in idautils.Functions():
        f = ida_funcs.get_func(ea)
        size = (f.end_ea - f.start_ea) if f else 0
        try:
            seg = idaapi.get_segm_name(idaapi.getseg(ea))
        except Exception:
            seg = "?"
        rows.append([hex(ea), ida_funcs.get_func_name(ea), size, seg])
    out.update(
        ok=True,
        image_base=hex(idaapi.get_imagebase()),
        input=idaapi.get_input_file_path(),
        nfuncs=len(rows),
        funcs=rows,
    )
except Exception:
    out["err"] = traceback.format_exc()

path = PARAMS["out"]
with open(path, "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False)
print("WROTE", path, "ok=", out.get("ok"), "funcs=", out.get("nfuncs"))
