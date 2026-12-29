# -*- coding: utf-8 -*-
# 通用全量反编译导出(参数化服务名)
import os, sys, json
import idaapi, idautils, idc, ida_hexrays

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()

svc = idc.ARGV[1] if len(idc.ARGV) > 1 else "svc"
OUTDIR = r"C:\IDA93sp2\%s_pseudo" % svc
os.makedirs(OUTDIR, exist_ok=True)

SHARD = 500
funcs = list(idautils.Functions())
print("TOTAL", svc, len(funcs))
shard_idx = 0
buf = {}
for fea in funcs:
    try:
        cf = ida_hexrays.decompile(fea)
        txt = str(cf) if cf else ""
    except Exception:
        txt = ""
    buf[hex(fea)] = txt
    if len(buf) >= SHARD:
        json.dump(buf, open(os.path.join(OUTDIR, "shard_%03d.json" % shard_idx), "w", encoding="utf-8"))
        shard_idx += 1
        buf = {}
if buf:
    json.dump(buf, open(os.path.join(OUTDIR, "shard_%03d.json" % shard_idx), "w", encoding="utf-8"))
    shard_idx += 1
print("ALLDONE", svc, shard_idx)
idc.qexit(0)
