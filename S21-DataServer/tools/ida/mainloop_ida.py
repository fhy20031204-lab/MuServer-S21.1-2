# -*- coding: utf-8 -*-
# 第六轮: 从 0x140096fc0 继续,并加宽 — 找DataServer主收包循环。
# 主循环特征: recv/WSARecv 引用 + 大 switch。直接搜 import recv 相关函数的所有 caller。
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_name

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_main_loop.json"

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception:
        return None

def callers_of(fea):
    out = set()
    for xr in idautils.XrefsTo(fea):
        f = ida_funcs.get_func(xr.frm)
        if f and f.start_ea != fea:
            out.add(f.start_ea)
    return out

# 找 WSARecv/recv 的 thunk
recv_funcs = []
for fea in idautils.Functions():
    n = ida_name.get_name(fea)
    if n in ("recv", "WSARecv", "WSAAsyncSelect", "send", "WSASend"):
        recv_funcs.append((n, fea))
print("recv thunks:", [(n, hex(e)) for n, e in recv_funcs])

nodes = {}
frontier = set()
for n, fea in recv_funcs:
    cs = callers_of(fea)
    print(n, hex(fea), "callers:", [hex(c) for c in cs][:10])
    frontier |= cs

for depth in range(4):
    nxt = set()
    for fea in frontier:
        if fea in seen if False else fea in nodes:
            continue
        cs = callers_of(fea)
        nodes[fea] = {"callers": [hex(c) for c in sorted(cs)], "pc": decomp(fea)}
        nxt |= cs
    frontier = nxt - set(nodes)
    print("depth", depth, "新节点", len(frontier))
    if not frontier:
        break

json.dump({"imagebase": hex(idaapi.get_imagebase()), "nodes": {hex(k): v for k, v in nodes.items()}},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("MAINLOOP_OK n=%d" % len(nodes))
idc.qexit(0)
