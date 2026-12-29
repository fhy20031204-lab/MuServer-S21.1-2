# -*- coding: utf-8 -*-
# 第二轮: 反编译 195 个 SQL 函数 + 找调用者 + 提取立即数 head/sub 特征
import json, os
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_xref

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()

OUT = r"C:\IDA93sp2\ds_decomp.json"

# 载入上一轮 SQL 函数清单
prev = json.load(open(r"C:\IDA93sp2\ida_export.json", encoding="utf-8"))
sqlfuncs = sorted(int(x["func"], 16) for x in prev["sql_funcs"])

def imm_consts(fea):
    """函数内所有 mov reg, imm / cmp 的立即数(找 head/sub 特征)"""
    consts = set()
    f = ida_funcs.get_func(fea)
    if not f:
        return consts
    import ida_ua
    ea = f.start_ea
    while ea < f.end_ea:
        insn = ida_ua.insn_t()
        n = ida_ua.decode_insn(insn, ea)
        if n > 0:
            for op in insn.ops:
                if op.type == ida_ua.o_imm:
                    v = op.value
                    if 0 <= v <= 0xFFFF:
                        consts.add(v)
            ea += n
        else:
            ea += 1
    return consts

result = []
for fea in sqlfuncs:
    entry = {"ea": hex(fea), "sql": []}
    # 反编译
    try:
        cf = ida_hexrays.decompile(fea)
        entry["pseudocode"] = str(cf) if cf else None
    except Exception as e:
        entry["pseudocode"] = None
        entry["decomp_err"] = str(e)
    # SQL 串
    for item in idautils.FuncItems(fea):
        for xr in idautils.DataRefsFrom(item):
            s = ida_bytes_str(xr) if False else None
    import ida_bytes
    for item in idautils.FuncItems(fea):
        for xr in idautils.DataRefsFrom(item):
            s = ida_bytes.get_strlit_contents(xr, -1, 0)
            if s:
                t = s.decode("utf-8", "replace")
                up = t.upper()
                if up.startswith(("SELECT", "INSERT", "UPDATE", "DELETE", "EXEC", "DECLARE")):
                    entry["sql"].append(t[:200])
    # 调用者
    callers = set()
    for xr in idautils.XrefsTo(fea):
        cf2 = ida_funcs.get_func(xr.frm)
        if cf2:
            callers.add(cf2.start_ea)
    entry["callers"] = [hex(c) for c in sorted(callers)]
    # 调用者立即数(head 候选)
    entry["caller_consts"] = {}
    for c in callers:
        cs = imm_consts(c)
        # 只保留 byte 级可能 head/sub 的: 0..0xFF
        entry["caller_consts"][hex(c)] = sorted(v for v in cs if v <= 0x100)
    result.append(entry)

json.dump({"imagebase": hex(idaapi.get_imagebase()), "funcs": result},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("DECOMP_OK n=%d -> %s" % (len(result), OUT))
idc.qexit(0)
