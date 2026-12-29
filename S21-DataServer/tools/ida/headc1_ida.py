# -*- coding: utf-8 -*-
# 第八轮: IOCP 完成处理在回调里。换强特征: 找包头处理。
# DataServer 系 MU 协议: 包首 0xC1/0xC2/0xC3/0xC4, 第二字节=长度, 第三字节=head(功能)。
# 搜常量 0xC1 的比较 + 后续 switch(byte) 的函数。
import json
import idaapi, idautils, idc, ida_funcs, ida_hexrays, ida_bytes, ida_ua

idaapi.auto_wait()
ida_hexrays.init_hexrays_plugin()
OUT = r"C:\IDA93sp2\ds_head_c1.json"

def decomp(fea):
    try:
        cf = ida_hexrays.decompile(fea)
        return str(cf) if cf else None
    except Exception:
        return None

# 用上一轮 187 节点 + 更大范围: 扫描全部函数,找伪代码含 "0xC1" 比较的
prev = json.load(open(r"C:\IDA93sp2\ds_recv_chain.json", encoding="utf-8"))
nodes = [int(k, 16) for k in prev["nodes"]]

hits = []
for fea in nodes:
    pc = prev["nodes"][hex(fea)].get("pc") or ""
    if "0xC1" in pc or "== 193" in pc or "== 0xC1" in pc:
        hits.append(fea)
print("C1 候选:", [hex(h) for h in hits])

result = {hex(h): {"pc": decomp(h)} for h in hits}

# 也从 recv 完成例程 0x140078710 向下(它被设为完成回调)
print("completion callback 0x140078710:")
result["0x140078710"] = {"pc": decomp(0x140078710)}

json.dump({"imagebase": hex(idaapi.get_imagebase()), "hits": result},
          open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("C1_OK")
idc.qexit(0)
