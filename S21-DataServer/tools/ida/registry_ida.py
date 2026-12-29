# -*- coding: utf-8 -*-
# 第四轮: 找真正的包分发器。
# 已知: SQL函数(0x140008130等) ← 唯一 caller 0x1400296e0(公共DB会话包装)。
# 真正的 GameServer→DataServer 包处理应在: 接收线程读包头 → switch(head) → switch(sub) → 构造参数 → 调 0x1400296e0 的某个成员。
# 策略: 反编译 0x1400296e0, 看它是不是把"功能号"当参数; 以及找引用 SQL 函数地址的"注册表"(数组/表)
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_bytes, ida_search

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_registry.json"

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception:
        return None

prev = json.load(open(r"C:\IDA93sp2\ida_export.json", encoding="utf-8"))
sql_eas = [int(x["func"], 16) for x in prev["sql_funcs"]]

# 1) 找以"数据引用"方式引用 SQL 函数地址的代码(把函数地址存表 => vtable/注册)
table_refs = {}
for fea in sql_eas:
    for xr in idautils.XrefsTo(fea, 0):
        f = ida_funcs.get_func(xr.frm)
        frm = f.start_ea if f else xr.frm
        # 区分: call(在函数内) vs 数据引用(表)
        if xr.type in (idaapi.dr_O, idaapi.dr_W, idautils.ida_xref.fl_F) or not f:
            pass
        # 判断是否指令内引用
        seg = idaapi.getseg(xr.frm)
        is_code = seg and seg.type == idaapi.SEG_CODE
        key = "code" if (f and f.start_ea != fea) else ("self" if f else "data")
        # 更准确: 用 ida_ua 判断 frm 是否指令
        import ida_ua
        insn = ida_ua.insn_t()
        if ida_ua.decode_insn(insn, xr.frm) > 0:
            key = "insn"
        else:
            key = "data"
        if key == "data":
            print("函数地址被数据引用:", hex(fea), "<-", hex(xr.frm))

# 2) 反编译公共包装 0x1400296e0 与它的 callers(上游2层)
def dump_chain(fea, depth=0, seen=None):
    seen = seen or set()
    if fea in seen or depth > 2:
        return {}
    seen.add(fea)
    out = {}
    callers = set()
    for xr in idautils.XrefsTo(fea):
        f = ida_funcs.get_func(xr.frm)
        if f and f.start_ea != fea:
            callers.add(f.start_ea)
    out[hex(fea)] = {"callers": [hex(c) for c in sorted(callers)], "pc": decomp(fea)}
    for c in sorted(callers)[:8]:
        out.update(dump_chain(c, depth + 1, seen))
    return out

chain = dump_chain(0x1400296e0)
json.dump({"imagebase": hex(idaapi.get_imagebase()), "chain": chain},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("REGISTRY_OK chain=%d" % len(chain))
idc.qexit(0)
