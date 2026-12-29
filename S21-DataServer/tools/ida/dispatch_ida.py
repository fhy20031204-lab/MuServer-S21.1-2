# -*- coding: utf-8 -*-
# 第三轮: 定位包分发器。策略:
# 1. 找 "消息处理"特征 — SQL函数的调用者(非公共SQL包装)的反编译里应有包头 switch
# 2. 从 JoinServer/GS 侧 GD 发送函数对拍 — 但先看 DataServer 的 0x0E/0x05 家族
# 3. 导出公共包装 0x1400296e0 及其 callers 的 callers (一级上游)
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_bytes

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()

OUT = r"C:\IDA93sp2\ds_dispatch.json"

prev = json.load(open(r"C:\IDA93sp2\ds_decomp.json", encoding="utf-8"))
COMMON = {0x1400296e0, 0x1400510b0, 0x14001e890, 0x140042ed0, 0x14000d580, 0x140053800}

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception as e:
        return None

def sqls_of(fea):
    out = []
    for item in idautils.FuncItems(fea):
        for xr in idautils.DataRefsFrom(item):
            s = ida_bytes.get_strlit_contents(xr, -1, 0)
            if s:
                t = s.decode("utf-8", "replace")
                if t.upper().startswith(("SELECT", "INSERT", "UPDATE", "DELETE", "EXEC", "DECLARE")):
                    out.append(t[:160])
    return out

# 收集 SQL 函数的直接 callers(排除公共包装), 再反编译这些 caller,并向上再走一层
sql_eas = sorted(int(x["func"], 16) for x in json.load(open(r"C:\IDA93sp2\ida_export.json", encoding="utf-8"))["sql_funcs"])
mid = {}   # caller -> set(sql funcs)
for fea in sql_eas:
    for xr in idautils.XrefsTo(fea):
        f = ida_funcs.get_func(xr.frm)
        if f and f.start_ea not in COMMON:
            mid.setdefault(f.start_ea, set()).add(fea)

print("mid-level funcs:", len(mid))

result = []
for mfea, sqlset in sorted(mid.items()):
    entry = {"ea": hex(mfea), "sql_children": [hex(s) for s in sorted(sqlset)],
             "sqls": sqls_of(mfea), "pseudocode": decomp(mfea)}
    # 上游
    ups = set()
    for xr in idautils.XrefsTo(mfea):
        f = ida_funcs.get_func(xr.frm)
        if f:
            ups.add(f.start_ea)
    entry["upstream"] = [hex(u) for u in sorted(ups)]
    entry["upstream_decomp"] = {hex(u): decomp(u) for u in sorted(ups)}
    result.append(entry)

json.dump({"imagebase": hex(idaapi.get_imagebase()), "mid": result},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("DISPATCH_OK mid=%d -> %s" % (len(result), OUT))
idc.qexit(0)
