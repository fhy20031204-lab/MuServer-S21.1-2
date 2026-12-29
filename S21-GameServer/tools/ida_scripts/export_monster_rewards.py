# -*- coding: utf-8 -*-
"""Export native monster reward routing, formula-call machine context and Renewal globals.

Run through the repository wrapper, e.g.:
  python tools/gs_ida.py script ida_db/s21/GameServerU.exe.i64 --py tools/ida_scripts/export_monster_rewards.py --out reverse-artifacts/monster_reward_evidence.json

PARAMS: out (optional JSON path, supplied by gs_ida.py)
"""
import json
import traceback

import ida_auto
import ida_bytes
import ida_funcs
import ida_hexrays
import ida_idaapi
import ida_name
import idaapi
import idautils
import idc


def hx(ea):
    return "0x%X" % ea


def insn(ea):
    line = idc.generate_disasm_line(ea, 0) or ""
    raw = ida_bytes.get_bytes(ea, max(1, idc.get_item_size(ea))) or b""
    return {"ea": hx(ea), "bytes": raw.hex(" "), "text": line}


def func_info(ea, include_disasm=False):
    f = ida_funcs.get_func(ea)
    if not f:
        return None
    chunks = []
    for start, end in idautils.Chunks(ea):
        chunk = {"start": hx(start), "end": hx(end)}
        if include_disasm:
            chunk["instructions"] = [insn(x) for x in idautils.Heads(start, end)
                                      if ida_bytes.is_code(ida_bytes.get_flags(x))]
        chunks.append(chunk)
    out = {"start": hx(f.start_ea), "end": hx(f.end_ea), "name": ida_funcs.get_func_name(ea),
           "chunks": chunks}
    if ida_hexrays.init_hexrays_plugin():
        try:
            cfunc = ida_hexrays.decompile(ea)
            out["pseudocode"] = str(cfunc) if cfunc else ""
        except Exception as e:
            out["decompile_error"] = repr(e)
    return out


def caller_sites(target):
    rows = []
    for xr in idautils.CodeRefsTo(target, 0):
        f = ida_funcs.get_func(xr)
        rows.append({"site": hx(xr), "caller": hx(f.start_ea) if f else None,
                     "caller_name": ida_funcs.get_func_name(f.start_ea) if f else None,
                     "instruction": insn(xr)})
    return rows


def call_windows(func_ea, target):
    f = ida_funcs.get_func(func_ea)
    if not f:
        return []
    out = []
    for ea in idautils.FuncItems(f.start_ea):
        if not ida_bytes.is_code(ida_bytes.get_flags(ea)):
            continue
        mnem = (idc.print_insn_mnem(ea) or "").lower()
        if mnem != "call":
            continue
        op0 = idc.get_operand_value(ea, 0)
        # Direct calls are preferred. For indirect calls retain nearby call operands
        # that IDA resolves to the target through a code xref.
        if op0 != target and target not in list(idautils.CodeRefsFrom(ea, 0)):
            continue
        items = list(idautils.FuncItems(f.start_ea))
        try:
            pos = items.index(ea)
        except ValueError:
            pos = 0
        lo = max(0, pos - 40)
        hi = min(len(items), pos + 9)
        out.append({"call": hx(ea), "target": hx(target), "window": [insn(x) for x in items[lo:hi]
                                                                      if ida_bytes.is_code(ida_bytes.get_flags(x))]})
    return out


def data_refs(ea):
    return [{"site": hx(x), "function": hx(ida_funcs.get_func(x).start_ea) if ida_funcs.get_func(x) else None,
             "function_name": ida_funcs.get_func_name(ida_funcs.get_func(x).start_ea) if ida_funcs.get_func(x) else None,
             "instruction": insn(x)} for x in idautils.DataRefsTo(ea)]


result = {"ok": False}
try:
    ida_auto.auto_wait()
    targets = {
        "settle_dispatch": 0x140409170,
        "renewal_wrapper": 0x1403FBED0,
        "legacy_formula": 0x1403F9D60,
        "renewal_party": 0x1403FB380,
        "traditional_party": 0x1403FA570,
        "solo_contribution": 0x1403F95B0,
        "money_drop": 0x1403C1540,
        "party_prune_legacy": 0x1403C56A0,
        "party_prune_configured": 0x1403C5770,
        "formula_eval": 0x140309360,
        "tree_or_list_helper": 0x140017820,
        "tree_insert_helper": 0x140018250,
        "renewal_config_loader": 0x14044FB10,
    }
    funcs = {}
    for name, ea in targets.items():
        funcs[name] = func_info(ea, include_disasm=(name in ("renewal_wrapper", "renewal_config_loader", "tree_or_list_helper", "tree_insert_helper")))

    formula_calls = {}
    for name in ("legacy_formula", "renewal_party", "traditional_party", "solo_contribution"):
        ea = targets[name]
        formula_calls[name] = call_windows(ea, targets["formula_eval"])

    globals_refs = {}
    for ea in range(0x1444D4B18, 0x1444D4B6C + 1, 4):
        globals_refs[hx(ea)] = data_refs(ea)

    refs = {name: caller_sites(ea) for name, ea in targets.items()}
    result.update({"ok": True, "input": idaapi.get_input_file_path(),
                   "image_base": hx(idaapi.get_imagebase()), "targets": targets,
                   "functions": funcs, "formula_call_windows": formula_calls,
                   "renewal_global_refs": globals_refs, "callers": refs})
except Exception:
    result["err"] = traceback.format_exc()

out_path = PARAMS["out"]
with open(out_path, "w", encoding="utf-8") as f:
    json.dump(result, f, ensure_ascii=False, indent=2)
print("WROTE", out_path, "ok=", result.get("ok"))
