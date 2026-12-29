# -*- coding: utf-8 -*-
# 第五轮: 换角度 — 不从 SQL 函数向上,而是找"接收包处理主函数"。
# 特征: DataServer 处理 C1/C2/C3/C4 包头。原版 MU 协议 DataServer 端 head: 0x00(注册),0x05(仓库),0x0E(角色)等。
# 找法: 搜反编译全部函数中含 0x0E/0x05 switch 或被 socket recv 调用的处理链。
# 更可靠: 抓 sub_1400296E0 的间接调用者 — thunk 0x140029580 的 xref; 以及找导出表。
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_bytes, ida_entry

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_chain2.json"

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception:
        return None

# thunk 0x140029580 的所有引用(含间接)
refs_thunk = [hex(x.frm) for x in idautils.XrefsTo(0x140029580, 0)]
refs_impl = [hex(x.frm) for x in idautils.XrefsTo(0x1400296E0, 0)]
print("thunk refs:", refs_thunk[:20])
print("impl refs:", refs_impl[:20])

# 收集这些 ref 所在函数并反编译(向上3层)
def callers_of(fea):
    out = set()
    for xr in idautils.XrefsTo(fea):
        f = ida_funcs.get_func(xr.frm)
        if f and f.start_ea != fea:
            out.add(f.start_ea)
    return out

seen = {}
frontier = set()
for r in refs_thunk + refs_impl:
    f = ida_funcs.get_func(int(r, 16))
    if f:
        frontier.add(f.start_ea)

for depth in range(3):
    nxt = set()
    for fea in frontier:
        if fea in seen:
            continue
        cs = callers_of(fea)
        seen[fea] = {"callers": [hex(c) for c in sorted(cs)], "pc": decomp(fea)}
        nxt |= cs
    frontier = nxt - set(seen)

json.dump({"imagebase": hex(idaapi.get_imagebase()), "nodes": {hex(k): v for k, v in seen.items()}},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("CHAIN2_OK n=%d" % len(seen))
idc.qexit(0)
