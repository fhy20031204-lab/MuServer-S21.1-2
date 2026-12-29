# -*- coding: utf-8 -*-
"""gs_ida 载荷：按地址反编译（Hex-Rays）。

PARAMS:
  out    (str)   结果 JSON 路径
  addrs  (list)  ["0x140395E60", ...]
输出:
  {ok, input, code: {addr: 伪码文本}, failed: {addr: 原因}}
"""
import json
import traceback

import idaapi
import ida_hexrays

out = {"ok": False, "code": {}, "failed": {}}
try:
    idaapi.auto_wait()
    if not ida_hexrays.init_hexrays_plugin():
        raise RuntimeError("Hex-Rays 初始化失败（该 IDB 无反编译器授权或插件未加载）")
    for a in PARAMS.get("addrs", []):
        ea = int(a, 16)
        try:
            cf = ida_hexrays.decompile(ea)
            out["code"][a] = str(cf) if cf is not None else ""
            if cf is None:
                out["failed"][a] = "decompile 返回 None"
        except Exception as e:
            out["code"][a] = ""
            out["failed"][a] = repr(e)
    out.update(ok=True, input=idaapi.get_input_file_path(), image_base=hex(idaapi.get_imagebase()))
except Exception:
    out["err"] = traceback.format_exc()

path = PARAMS["out"]
with open(path, "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False)
print("WROTE", path, "ok=", out.get("ok"), "addrs=", len(PARAMS.get("addrs", [])))
