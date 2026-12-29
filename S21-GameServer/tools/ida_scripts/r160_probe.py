# -*- coding: utf-8 -*-
"""R160 载荷：一次会话内做三件事（S21 脱壳 GS）。
  PARAMS = {
    "out":     结果 JSON 路径
    "addrs":   [hex...]            要反编译的消费者地址
    "only21":  ["sub_XXXX", ...]   只存在于 S21 的函数名（来自 gs_s20_s21_func_delta.tsv）
    "keys":    ["Doppelganger", ...]  族关键字（用于 string→xref 定族）
  }
产出 {ok, image_base, nfuncs, code{addr:text}, funcs{name:{ea,size,strings[],callees}},
      fam{keyword:[{s,ea,name}...]}, err}
"""
import json
import idaapi
import idautils
import idc
import ida_funcs
import ida_bytes
import ida_nalt
import ida_name
import ida_hexrays
import ida_lines
import ida_pro

PARAMS = dict(globals().get("PARAMS", {}) or {})
# gs_ida.py 的 script 子命令只透传 {"out"}；其余参数从固定侧车取（同一轮固化的唯一入口）
import os as _os
_SIDE = r"C:\Temp\gsr160\r160_params.json"
if _os.path.isfile(_SIDE):
    try:
        _side = json.load(open(_SIDE, encoding="utf-8"))
        for _k, _v in _side.items():
            PARAMS.setdefault(_k, _v)
    except Exception:
        pass

OUT = PARAMS.get("out") or r"C:\Temp\gsr160\s21_probe.json"
ADDRS = PARAMS.get("addrs") or []
ONLY21 = PARAMS.get("only21") or []
KEYS = PARAMS.get("keys") or []

res = {"ok": False, "image_base": None, "nfuncs": 0, "code": {}, "funcs": {}, "fam": {}, "err": None}


def log(msg):
    print("[r160] %s" % msg, flush=True)


def func_strings(ea, limit=12):
    """取该函数体内引用到的字符串字面量（去重、截断）。"""
    out = []
    seen = set()
    f = ida_funcs.get_func(ea)
    if not f:
        return out
    for insn in idautils.Heads(f.start_ea, f.end_ea):
        for xr in idautils.DataRefsFrom(insn):
            if xr in seen:
                continue
            seen.add(xr)
            s = ida_bytes.get_strlit_contents(xr, -1, ida_nalt.STRTYPE_C)
            if not s:
                continue
            try:
                t = s.decode("utf-8", "replace")
            except Exception:
                continue
            if len(t) < 3:
                continue
            out.append(t[:180])
            if len(out) >= limit:
                return out
    return out


def resolve(name):
    ea = idc.get_name_ea_simple(name)
    if ea == idaapi.BADADDR:
        try:
            ea = int(name, 16) if name.lower().startswith("0x") else idaapi.BADADDR
        except Exception:
            ea = idaapi.BADADDR
    return ea


try:
    idaapi.auto_wait()
    res["image_base"] = idaapi.get_imagebase()
    res["nfuncs"] = ida_funcs.get_func_qty()
    log("base=%x funcs=%d" % (res["image_base"], res["nfuncs"]))

    # ① 指定地址反编译
    if ADDRS:
        try:
            ida_hexrays.init_hexrays_plugin()
            cfs = ida_hexrays.decompile_many_many  # noqa: F841  (存在性探测)
        except Exception:
            pass
        for a in ADDRS:
            try:
                ea = int(a, 16)
            except Exception:
                res["code"][a] = "<bad addr>"
                continue
            f = ida_funcs.get_func(ea)
            if not f:
                # 不是函数头 ⇒ 取所在函数
                f = ida_funcs.get_func(ea)
            if not f:
                res["code"][a] = "<no func>"
                continue
            name = idc.get_func_name(f.start_ea) or ("sub_%X" % f.start_ea)
            try:
                cf = ida_hexrays.decompile(f.start_ea)
                txt = ida_lines.tag_remove(str(cf)) if cf else "<decompile null>"
            except Exception as e:
                txt = "<hexrays fail: %s>" % e
            res["code"][name] = {"addr": "0x%X" % f.start_ea, "size": f.end_ea - f.start_ea,
                                 "text": txt[:120000]}
        log("decompiled %d addrs" % len(res["code"]))

    # ② 只存在于 S21 的函数：大小 + 串 + 直接被调数
    for nm in ONLY21:
        ea = resolve(nm)
        if ea == idaapi.BADADDR:
            res["funcs"][nm] = {"missing": True}
            continue
        f = ida_funcs.get_func(ea)
        if not f:
            res["funcs"][nm] = {"missing": True}
            continue
        callees = 0
        seen = set()
        for insn in idautils.Heads(f.start_ea, f.end_ea):
            for xr in idautils.CodeRefsFrom(insn, 0):
                cf = ida_funcs.get_func(xr)
                if cf and cf.start_ea not in seen and cf.start_ea != f.start_ea:
                    seen.add(cf.start_ea)
        callees = len(seen)
        callee_list = sorted(("0x%X" % e) for e in seen)[:40]
        res["funcs"][nm] = {
            "addr": "0x%X" % f.start_ea,
            "size": f.end_ea - f.start_ea,
            "callees": callees,
            "callee_list": callee_list,
            "strings": func_strings(f.start_ea),
        }
    log("only21 resolved %d" % sum(1 for v in res["funcs"].values() if not v.get("missing")))

    # ③ 族关键字 → 串 → 引用函数
    if KEYS:
        for s in idautils.Strings():
            try:
                t = str(s)
            except Exception:
                continue
            hit = [k for k in KEYS if k in t]
            if not hit:
                continue
            for k in hit:
                lst = res["fam"].setdefault(k, [])
                if len(lst) >= 60:
                    continue
                for xr in idautils.XrefsTo(s.ea, 0):
                    f = ida_funcs.get_func(xr.frm)
                    nm = idc.get_func_name(f.start_ea) if f else "<data>"
                    lst.append({"s": t[:160], "ea": "0x%X" % (f.start_ea if f else 0), "name": nm})
        log("fam keys=%d" % len(res["fam"]))

    res["ok"] = True
except Exception as e:
    import traceback
    res["err"] = "%s\n%s" % (e, traceback.format_exc()[:2000])

with open(OUT, "w", encoding="utf-8") as fh:
    json.dump(res, fh, ensure_ascii=False)
log("WROTE %s" % OUT)
ida_pro.qexit(0)
