# -*- coding: utf-8 -*-
# 第九轮: 全量反编译前 4000 个函数可能太慢; 改为聪明做法 —
# 在 .text 里字节级搜 "switch on byte at offset 2" 的模式很难。
# 直接搜全局串! 原版 DataServer 日志串有 "[DataServer]" 或处理日志。更直接:
# 搜伪代码中偏移访问 p[2] (包头 head) 特征: "a2 + 2"、"v? + 2" 太泛。
# 强信号: 完成回调 0x140078710 的下游(它把收到的数据塞进 ring buffer,然后某个线程处理)。
# 从 0x140078710 向下找它调用的"投递/唤醒"函数,再找处理线程。
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_bytes

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_down.json"

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception:
        return None

def callees(fea):
    out = set()
    f = ida_funcs.get_func(fea)
    if not f:
        return out
    for item in idautils.FuncItems(fea):
        for xr in idautils.CodeRefsFrom(item, 0):
            t = ida_funcs.get_func(xr)
            if t and t.start_ea != fea:
                out.add(t.start_ea)
    return out

# 从完成回调向下 3 层
seen = {}
frontier = [0x140078710]
for depth in range(3):
    nxt = set()
    for fea in frontier:
        if fea in seen:
            continue
        cs = callees(fea)
        seen[fea] = {"callees": [hex(c) for c in sorted(cs)], "pc": decomp(fea)}
        nxt |= cs
    frontier = nxt - set(seen)
    print("down depth", depth, "累计", len(seen), "前沿", len(frontier))

json.dump({"imagebase": hex(idaapi.get_imagebase()),
           "nodes": {hex(k): v for k, v in seen.items()}},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("DOWN_OK n=%d" % len(seen))
idc.qexit(0)
