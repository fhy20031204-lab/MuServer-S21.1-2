# -*- coding: utf-8 -*-
"""R163 载荷：把指定函数体内**每一个字符串引用**按地址顺序列出（内容 + IDA 给它的操作数名）。

用途：`aItemgetRejectS_7` 这类被 IDA 自动改名的引用，光看伪码无法知道它到底对应哪条
`[ItemGet][Reject] …` 串 —— 本载荷把「函数内引用点 → 串内容」一次性对齐。
PARAMS: {"out": path, "funcs": ["0x140395E60", ...]}
"""
import json
import idaapi
import idautils
import idc
import ida_funcs
import ida_bytes
import ida_nalt
import ida_lines
import ida_pro

PARAMS = dict(globals().get("PARAMS", {}) or {})
import os as _os
_SIDE = r"C:\Temp\gsr163\r163_params.json"
if _os.path.isfile(_SIDE):
    try:
        for _k, _v in json.load(open(_SIDE, encoding="utf-8")).items():
            PARAMS.setdefault(_k, _v)
    except Exception:
        pass

OUT = PARAMS.get("out") or r"C:\Temp\gsr163\out.json"
FUNCS = PARAMS.get("funcs") or []
res = {"ok": False, "funcs": {}, "err": None}


def read_str(ea):
    for kind in (ida_nalt.STRTYPE_C, ida_nalt.STRTYPE_C_16):
        s = ida_bytes.get_strlit_contents(ea, -1, kind)
        if s:
            try:
                return s.decode("utf-8", "replace")
            except Exception:
                return repr(s)
    return None


try:
    idaapi.auto_wait()
    for faddr in FUNCS:
        ea0 = int(faddr, 16)
        f = ida_funcs.get_func(ea0)
        if not f:
            res["funcs"][faddr] = {"error": "no func"}
            continue
        rows = []
        for insn in idautils.Heads(f.start_ea, f.end_ea):
            for xr in idautils.DataRefsFrom(insn):
                s = read_str(xr)
                if s is None:
                    continue
                # IDA 在伪码里显示的操作数名（aItemgetRejectS_7 等）
                disp = idc.get_name(xr, idaapi.GN_VISIBLE) or idc.get_name(xr) or ""
                rows.append({"insn": "0x%X" % insn, "str_ea": "0x%X" % xr,
                             "name": disp, "text": s[:200]})
        # 去重：同一 (name,text)
        seen = set()
        uniq = []
        for r in rows:
            k = (r["name"], r["text"])
            if k in seen:
                continue
            seen.add(k)
            uniq.append(r)
        res["funcs"][faddr] = {"addr": "0x%X" % f.start_ea, "size": f.end_ea - f.start_ea, "strings": uniq}
    res["ok"] = True
except Exception as e:
    import traceback
    res["err"] = "%s\n%s" % (e, traceback.format_exc()[:2000])

with open(OUT, "w", encoding="utf-8") as fh:
    json.dump(res, fh, ensure_ascii=False)
print("WROTE", OUT)
ida_pro.qexit(0)
