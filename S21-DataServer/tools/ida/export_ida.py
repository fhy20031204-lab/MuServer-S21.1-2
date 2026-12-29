# -*- coding: utf-8 -*-
# IDA 批处理: 导出函数清单 + SQL串xref函数识别 + 数据节字符串交叉引用
# 用法: idat.exe -A -S"export_ida.py out.json" test_ds.i64
import json, os, sys
import idaapi, idautils, idc, ida_funcs, ida_name, ida_bytes

idaapi.auto_wait()

out_path = os.environ.get("IDA_EXPORT_JSON") or (
    idc.ARGV[1] if len(idc.ARGV) > 1 else r"C:\IDA93sp2\ida_export.json")

funcs = []
for fea in idautils.Functions():
    f = ida_funcs.get_func(fea)
    name = ida_name.get_name(fea)
    funcs.append({"ea": hex(fea), "end": hex(f.end_ea), "size": f.end_ea - fea, "name": name})

# 对每个函数,收集其引用的可读 ASCII 串(截取特征: SELECT/INSERT/UPDATE/DELETE/EXEC/%d 等)
import ida_xref
str_cache = {}

def get_str(ea):
    if ea in str_cache:
        return str_cache[ea]
    s = ida_bytes.get_strlit_contents(ea, -1, 0)
    v = s.decode("utf-8", "replace") if s else None
    str_cache[ea] = v
    return v

KEY = ("SELECT", "INSERT", "UPDATE", "DELETE", "EXEC ", "EXEC(", "exec ", "declare", "DECLARE")
result = []
for fdict in funcs:
    fea = int(fdict["ea"], 16)
    f = ida_funcs.get_func(fea)
    sqls, heads = [], []
    for itemHead in idautils.FuncItems(fea):
        for xr in idautils.DataRefsFrom(itemHead):
            s = get_str(xr)
            if not s:
                continue
            up = s.upper()
            if any(up.startswith(k) for k in KEY):
                sqls.append(s[:200])
            # head 分发特征: switch/if 后的常量在指令里,不在这;先收全部短串供人工筛
            elif 0 < len(s) <= 60 and s.isprintable():
                heads.append(s)
    if sqls:
        result.append({"func": fdict["ea"], "name": fdict["name"], "sql": sqls})

data = {"imagebase": hex(idaapi.get_imagebase()), "nfuncs": len(funcs), "sql_funcs": result,
        "funcs_sample": funcs[:50]}
with open(out_path, "w", encoding="utf-8") as fp:
    json.dump(data, fp, ensure_ascii=False, indent=1)
print("EXPORT_OK funcs=%d sql_funcs=%d -> %s" % (len(funcs), len(result), out_path))
idc.qexit(0)
