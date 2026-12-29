# -*- coding: utf-8 -*-
# 全量反编译 DataServer 全部函数 -> 伪代码库(分片存文件,防内存爆)
import os
import idaapi, idautils, idc, ida_funcs, ida_hexrays

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()

OUTDIR = r"C:\IDA93sp2\ds_pseudo"
os.makedirs(OUTDIR, exist_ok=True)

SHARD = 500
funcs = list(idautils.Functions())
print("总函数:", len(funcs))

shard_idx = 0
buf = {}
for i, fea in enumerate(funcs):
    try:
        cf = ida_hexrays.decompile(fea)
        txt = str(cf) if cf else ""
    except Exception:
        txt = ""
    buf[hex(fea)] = txt
    if len(buf) >= SHARD:
        json_path = os.path.join(OUTDIR, "shard_%03d.json" % shard_idx)
        import json as _j
        _j.dump(buf, open(json_path, "w", encoding="utf-8"))
        print("shard", shard_idx, "done", len(buf))
        shard_idx += 1
        buf = {}

if buf:
    import json as _j
    _j.dump(buf, open(os.path.join(OUTDIR, "shard_%03d.json" % shard_idx), "w", encoding="utf-8"))
    shard_idx += 1
print("ALLDONE shards=%d" % shard_idx)
idc.qexit(0)
