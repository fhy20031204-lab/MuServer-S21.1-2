# -*- coding: utf-8 -*-
# 第七轮: recv 不是命名函数(未建 thunk)。改从 IAT 找: 引用 ws2_32 的 recv/WSARecv IAT 槽的代码
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_name, ida_nalt

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_recv_chain.json"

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

# 枚举 IAT 里 ws2_32 相关项
targets = {}
for i in range(ida_nalt.get_import_module_qty()):
    mod = ida_nalt.get_import_module_name(i)
    if not mod or "ws2" not in mod.lower():
        continue
    def cb(ea, name, ord_):
        if name and name in ("recv", "WSARecv", "WSAAsyncSelect", "send", "WSASend", "accept", "WSAAccept"):
            targets[name] = ea
        return True
    ida_nalt.enum_import_names(i, cb)
print("IAT:", {k: hex(v) for k, v in targets.items()})

nodes = {}
frontier = set()
for n, ea in targets.items():
    cs = callers_of(ea)
    print(n, hex(ea), "callers:", [hex(c) for c in cs][:8])
    frontier |= cs

for depth in range(4):
    nxt = set()
    for fea in frontier:
        if fea in nodes:
            continue
        cs = callers_of(fea)
        nodes[fea] = {"callers": [hex(c) for c in sorted(cs)], "pc": decomp(fea)}
        nxt |= cs
    frontier = nxt - set(nodes)
    print("depth", depth, "累计", len(nodes), "前沿", len(frontier))
    if not frontier:
        break

json.dump({"imagebase": hex(idaapi.get_imagebase()),
           "nodes": {hex(k): v for k, v in nodes.items()}},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("RECVCHAIN_OK n=%d" % len(nodes))
idc.qexit(0)
