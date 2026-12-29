# -*- coding: utf-8 -*-
"""gs_ida 载荷：vtable / 函数指针 / 间接调用点 全量导出（刀17）。

为什么需要它：`gs_frame_sweep.py` 的调用图只有**直接** `sub_XXXX(` 边，
85 个 U-L2 里有 23 个（`NOSEND-IND`）的子树含函数指针调用 ⇒ 图不完整。
伪码库给不出指针目标，只有 IDA 的**数据段**能给出。

PARAMS:
  out  (str)  结果 JSON 路径
输出:
  {ok, image_base, input, nfuncs, ncode_insns,
   nindirect, nptrdata, nvtable, nslot,
   indirect:  [[func_ea, call_ea, kind, disp, slot_ea, direct_target], ...]
              kind = mem（call qword ptr ds:slot）/ displ（call [reg+disp]）/ reg（call reg）
   ptrdata:   [[data_ea, target_ea], ...]      # 数据段里指向代码的 qword
   vtables:   [[base_ea, [target_ea, ...]], ...]  # 连续 ≥2 个代码指针的 run
  }
"""
import json
import traceback

import idaapi
import idautils
import ida_bytes
import ida_funcs
import ida_gdl
import ida_segment
import ida_ua
import ida_allins
import idc

out = {"ok": False}

O_MEM = ida_ua.o_mem
O_IMM = ida_ua.o_imm
O_DISPL = ida_ua.o_displ
O_PHRASE = ida_ua.o_phrase
O_REG = ida_ua.o_reg
O_NEAR = ida_ua.o_near
O_FAR = ida_ua.o_far

# ★ 不能用 `insn.get_canon_feature() & CF_CALL` 判调用：IDA 9.5 里那个位与旧 SDK 不同，
#   实测会把 2,333 个「调用」里的 2,192 个落到 `get_func()==None` 的地址上（假站点）。
#   改用指令类型（itype）精确判：call / callni / callfi。
CALL_TYPES = {getattr(ida_allins, n) for n in ("NN_call", "NN_callni", "NN_callfi")
              if hasattr(ida_allins, n)}
MOV_TYPES = {getattr(ida_allins, n) for n in
             ("NN_mov", "NN_lea", "NN_movzx", "NN_movsx", "NN_movsxd")
             if hasattr(ida_allins, n)}


def rtti_of(vtable_ea, imgbase):
    """MSVC x64 RTTI：`vtable-8` → RTTICompleteObjectLocator → TypeDescriptor → 类名。

    COL 布局（x64）：
      +0x00 signature(DWORD)=1 · +0x04 offset · +0x08 cdOffset
      +0x0C pTypeDescriptor(RVA) · +0x10 pClassDescriptor(RVA) · +0x14 pSelf(RVA)
    TypeDescriptor：+0x00 vftable · +0x08 spare · +0x10 name（`.?AVClassName@@`）

    返回 (mangled, simple, ok_reason)。拿不到就 ("","",原因)。
    """
    if vtable_ea < 8:
        return "", "", "no-col"
    col = ida_bytes.get_qword(vtable_ea - 8)
    if not col or not ida_bytes.is_loaded(col):
        return "", "", "col-null"
    if ida_bytes.get_dword(col) != 1:
        return "", "", "sig!=1"
    p_type = ida_bytes.get_dword(col + 0x0C)
    if not p_type:
        return "", "", "no-typedesc"
    td = imgbase + p_type
    raw = ida_bytes.get_bytes(td + 0x10, 256) or b""
    name = raw.split(b"\x00")[0].decode("ascii", "replace")
    if not name:
        return "", "", "empty-name"
    simple = name
    for pre in (".?AV", ".?AU", ".?AW4", ".?AV"):
        if simple.startswith(pre):
            simple = simple[len(pre):]
            break
    simple = simple.split("@@")[0]
    # 模板名里常有 `?$` / `@` 分隔，粗清洗成人可读
    simple = simple.replace("?$", "<").replace("@", "::").replace("?>", ">")
    return name, simple, "ok"


def backslice_reg(call_ea, reg, fstart, insn2, maxn=30):
    """`call reg` 的回溯一层：找最近一次写该寄存器的指令，取它的源操作数。

    覆盖绝大多数虚调用形态：`mov rax, [rdx+18h]; call rax` ⇒ (displ, 0x18)。
    遇到分支/调用就放弃（不跨基本块瞎猜）。
    """
    cur = call_ea
    for _ in range(maxn):
        prev = idc.prev_head(cur)
        if prev == idc.BADADDR or (fstart and prev < fstart):
            return None
        cur = prev
        if ida_ua.decode_insn(insn2, cur) <= 0:
            continue
        if insn2.itype in CALL_TYPES:
            return None
        if len(insn2.ops) >= 1:
            op0 = insn2.ops[0]
            if op0.type == O_REG and op0.reg == reg:
                if insn2.itype in MOV_TYPES and len(insn2.ops) >= 2:
                    src = insn2.ops[1]
                    return (src.type, src.addr, src.value)
                return None
    return None

try:
    idaapi.auto_wait()
    base = idaapi.get_imagebase()

    code, data = [], []
    for s in idautils.Segments():
        seg = ida_segment.getseg(s)
        if seg is None:
            continue
        (code if (seg.perm & ida_segment.SEGPERM_EXEC) else data).append(
            (seg.start_ea, seg.end_ea))

    def in_ranges(ea, rs):
        for a, b in rs:
            if a <= ea < b:
                return True
        return False

    def is_code(ea):
        return in_ranges(ea, code)

    insn = ida_ua.insn_t()
    insn2 = ida_ua.insn_t()
    indirect, ptrdata = [], []
    seen_data = set()
    n_insns = 0
    n_nofunc = 0
    nfuncs = sum(1 for _ in idautils.Functions())

    for cs, ce in code:
        ea = cs
        while ea < ce:
            size = ida_ua.decode_insn(insn, ea)
            if size <= 0:
                ea += 1
                continue
            n_insns += 1
            f = ida_funcs.get_func(ea)
            fea = f.start_ea if f else 0

            # ── 间接调用点（itype 判，不用 CF_CALL）──
            if insn.itype in CALL_TYPES and len(insn.ops) >= 1:
                op = insn.ops[0]
                t = op.type
                if not fea:
                    n_nofunc += 1
                if t == O_MEM:
                    slot = op.addr
                    tgt = 0
                    if slot and ida_bytes.is_loaded(slot):
                        tgt = ida_bytes.get_qword(slot)
                    indirect.append([hex(fea), hex(ea), "mem", 0, hex(slot), hex(tgt) if tgt else "0"])
                elif t == O_DISPL:
                    indirect.append([hex(fea), hex(ea), "displ", int(op.addr), "0", "0"])
                elif t == O_PHRASE:
                    indirect.append([hex(fea), hex(ea), "phrase", 0, "0", "0"])
                elif t == O_REG:
                    bs = backslice_reg(ea, op.reg, fea, insn2)
                    if bs:
                        st, saddr, sval = bs
                        if st == O_DISPL:
                            indirect.append([hex(fea), hex(ea), "reg-displ", int(saddr), "0", "0"])
                        elif st == O_MEM:
                            tg = ida_bytes.get_qword(saddr) if (saddr and ida_bytes.is_loaded(saddr)) else 0
                            indirect.append([hex(fea), hex(ea), "reg-mem", 0,
                                             hex(saddr) if saddr else "0", hex(tg) if tg else "0"])
                        elif st in (O_IMM, O_NEAR):
                            indirect.append([hex(fea), hex(ea), "reg-imm", 0, "0", hex(sval)])
                        else:
                            indirect.append([hex(fea), hex(ea), "reg", 0, "0", "0"])
                    else:
                        indirect.append([hex(fea), hex(ea), "reg", 0, "0", "0"])
                # o_near / o_far = 直接调用，不需要

            # ── 数据段函数指针（vtable 的原料）──
            for i in range(len(insn.ops)):
                op = insn.ops[i]
                if op.type in (O_MEM, O_IMM):
                    a = op.addr
                    if a and in_ranges(a, data) and a not in seen_data:
                        seen_data.add(a)
                        if ida_bytes.is_loaded(a):
                            q = ida_bytes.get_qword(a)
                            if q and is_code(q):
                                ptrdata.append([hex(a), hex(q)])

            ea += size

    # ── vtable：从每个「前一个 qword 不是代码指针」的位置起，向后走连续代码指针 ──
    ptrset = {int(a, 16) for a, _ in ptrdata}
    vtables, used = [], set()
    n_named = 0
    for a in sorted(ptrset):
        if a in used or (a - 8) in ptrset:
            continue
        slots, cur = [], a
        while ida_bytes.is_loaded(cur):
            q = ida_bytes.get_qword(cur)
            if not (q and is_code(q)):
                break
            slots.append(q)
            used.add(cur)
            cur += 8
        if len(slots) >= 2:
            mangled, simple, reason = rtti_of(a, base)
            if simple:
                n_named += 1
            vtables.append([hex(a), [hex(x) for x in slots], mangled, simple, reason])

    # ── 刀19：块内抽象解释（类型数据流）──────────────────────────────
    # 目标：把 `call [obj+slot]` 的 obj 钉到**具体 vtable**。
    # 类型域： reg → ("vt", vt_ea) | ("obj", vt_ea) | ("unk",)
    #          loc(帧偏移) → vt_ea          （块内传播，跨块一律忘掉 —— 保守）
    #          global → vt_ea               （流程不敏感，两遍：先收集再解析）
    # 只在**同一基本块**内传播 ⇒ 结论对块内成立（跨块不猜）。
    VTSET = {int(v[0], 16) for v in vtables}
    XOR_T = getattr(ida_allins, "NN_xor", -1)
    LEA_T = getattr(ida_allins, "NN_lea", -2)

    def _val_of(op, regs, locs, gmap):
        if op.type == O_REG:
            return regs.get(op.reg)
        if op.type == O_MEM:
            vt = gmap.get(op.addr)
            return ("obj", vt) if vt else None
        return None

    def scan_blocks(fn, mode, gmap, calls_out, vtset):
        try:
            chart = list(ida_gdl.FlowChart(fn))
        except Exception:
            return                      # 有些函数（thunk/尾部块）建不出流图 —— 跳过，不猜
        for bb in chart:
            regs, locs = {}, {}
            ea = bb.start_ea
            while ea < bb.end_ea:
                size = ida_ua.decode_insn(insn, ea)
                if size <= 0:
                    ea += 1
                    continue
                it, ops = insn.itype, insn.ops
                if it in CALL_TYPES:
                    if mode == "calls" and len(ops) >= 1:
                        op = ops[0]
                        if op.type in (O_DISPL, O_PHRASE):
                            base_r = op.reg
                            disp = int(op.addr) if op.type == O_DISPL else 0
                            t = regs.get(base_r)
                            if t and t[0] == "obj" and disp >= 0 and disp % 8 == 0:
                                calls_out.append([hex(fn.start_ea), hex(ea),
                                                  hex(t[1]), disp // 8])
                    regs.clear()          # 调用会打乱易失寄存器
                    ea += size
                    continue
                if it in MOV_TYPES and len(ops) >= 2:
                    dst, src = ops[0], ops[1]
                    if dst.type == O_REG:
                        if it == LEA_T:
                            if src.type == O_MEM and src.addr in vtset:
                                regs[dst.reg] = ("vt", src.addr)
                            elif src.type == O_DISPL and src.addr in locs:
                                regs[dst.reg] = ("obj", locs[src.addr])
                            else:
                                regs[dst.reg] = ("unk",)
                        else:
                            regs[dst.reg] = _val_of(src, regs, locs, gmap) or ("unk",)
                    elif dst.type == O_MEM:
                        v = _val_of(src, regs, locs, gmap)
                        if mode == "globals" and v and v[0] == "vt":
                            old = gmap.get(dst.addr)
                            if old is None:
                                gmap[dst.addr] = v[1]
                            elif old != v[1]:
                                gmap[dst.addr] = -1        # 冲突 ⇒ 丢弃
                    elif dst.type == O_DISPL:
                        v = _val_of(src, regs, locs, gmap)
                        if v and v[0] == "vt":
                            locs[int(dst.addr)] = v[1]
                elif it == XOR_T and len(ops) >= 2 and ops[0].type == O_REG \
                        and ops[1].type == O_REG and ops[0].reg == ops[1].reg:
                    regs[ops[0].reg] = ("unk",)
                else:
                    if len(ops) >= 1 and ops[0].type == O_REG:
                        regs[ops[0].reg] = ("unk",)
                ea += size

    gmap = {}
    for fea in idautils.Functions():
        f = ida_funcs.get_func(fea)
        if f:
            scan_blocks(f, "globals", gmap, None, VTSET)
    gmap = {k: v for k, v in gmap.items() if v != -1}
    resolved = []
    for fea in idautils.Functions():
        f = ida_funcs.get_func(fea)
        if f:
            scan_blocks(f, "calls", gmap, resolved, VTSET)

    out.update(
        ok=True,
        image_base=hex(base),
        input=idaapi.get_input_file_path(),
        nfuncs=nfuncs,
        ncode_insns=n_insns,
        nindirect=len(indirect),
        nnofunc=n_nofunc,
        nptrdata=len(ptrdata),
        nvtable=len(vtables),
        nvtable_named=n_named,
        nslot=sum(len(v[1]) for v in vtables),
        indirect=indirect,
        ptrdata=ptrdata,
        vtables=vtables,
        nglobal_types=len(gmap),
        global_types=[[hex(k), hex(v)] for k, v in list(gmap.items())[:5000]],
        nresolved=len(resolved),
        resolved=resolved[:20000],
    )
except Exception:
    out["err"] = traceback.format_exc()

path = PARAMS["out"]
with open(path, "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False)
print("WROTE", path, "ok=", out.get("ok"),
      "indirect=", out.get("nindirect"), "vtable=", out.get("nvtable"),
      "slot=", out.get("nslot"), "ptrdata=", out.get("nptrdata"))
