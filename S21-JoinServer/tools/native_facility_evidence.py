#!/usr/bin/env python3
"""Precise static call-reference audit for selected JoinServer PE imports.

This script only reads the PE. It disassembles executable sections and reports
instruction-level direct calls, RIP-relative indirect calls/jumps to IAT slots,
their pdata function ranges, plus direct callers of those functions. It is not a
whole-program decompiler and does not claim to resolve packed.boot/runtime
callback dispatch.

Dependencies: pefile, capstone
Usage: python S21-JoinServer/tools/native_facility_evidence.py [PE]
"""
from __future__ import annotations

import argparse
import hashlib
from collections import defaultdict
from pathlib import Path

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_64, CS_GRP_CALL
from capstone.x86 import X86_OP_IMM, X86_OP_MEM, X86_REG_RIP


DEFAULT_PE = Path(__file__).resolve().parents[2] / "dump" / "unpacked_JoinServer.exe"
FOCUS = ("bind", "listen", "sendto", "SetTimer", "GetPrivateProfileIntA", "CreateThread")


def hx(value: int | None) -> str:
    return "—" if value is None else f"0x{value:016X}"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pe", nargs="?", type=Path, default=DEFAULT_PE)
    args = parser.parse_args()
    pe_path = args.pe.resolve()
    raw = pe_path.read_bytes()
    pe = pefile.PE(data=raw, fast_load=False)
    image_base = pe.OPTIONAL_HEADER.ImageBase
    md = Cs(CS_ARCH_X86, CS_MODE_64)
    md.detail = True

    sections = []
    for section_index, section in enumerate(pe.sections):
        start = image_base + section.VirtualAddress
        end = start + max(section.Misc_VirtualSize, section.SizeOfRawData)
        executable = bool(section.Characteristics & 0x20000000)
        name = section.Name.rstrip(b"\0").decode("ascii", "replace") or f"section_{section_index}"
        sections.append((start, end, name, executable))

    def section_for(va: int):
        return next((s for s in sections if s[0] <= va < s[1]), None)

    imports: dict[int, tuple[str, str]] = {}
    for entry in getattr(pe, "DIRECTORY_ENTRY_IMPORT", []):
        dll = entry.dll.decode("ascii", "replace")
        for imp in entry.imports:
            name = imp.name.decode("ascii", "replace") if imp.name else f"ordinal_{imp.ordinal}"
            imports[imp.address] = (name, dll)
    focused_iat = {va: value for va, value in imports.items() if value[0] in FOCUS}

    pdata = []
    for entry in getattr(pe, "DIRECTORY_ENTRY_EXCEPTION", []):
        pdata.append((image_base + entry.struct.BeginAddress, image_base + entry.struct.EndAddress))
    pdata.sort()

    def function_for(va: int):
        # pdata is sorted and modest in size; binary search keeps the script simple.
        lo, hi = 0, len(pdata)
        while lo < hi:
            mid = (lo + hi) // 2
            if pdata[mid][0] <= va:
                lo = mid + 1
            else:
                hi = mid
        if lo:
            begin, end = pdata[lo - 1]
            if begin <= va < end:
                return begin, end
        return None

    instructions = []
    # Decode pdata-described functions independently. A linear sweep from the
    # start of .text stops at embedded opaque bytes, while pdata provides
    # defensible boundaries for the recovered, ordinary code.
    for begin, end in pdata:
        sec = section_for(begin)
        if not sec or not sec[3] or end > sec[1]:
            continue
        try:
            file_offset = pe.get_offset_from_rva(begin - image_base)
            last_offset = pe.get_offset_from_rva(end - image_base - 1) + 1
        except Exception:
            continue
        for insn in md.disasm(raw[file_offset:last_offset], begin):
            instructions.append((insn, sec[2]))

    # Resolve tiny compiler/linker import thunks (JMP [rip+IAT]) as aliases.
    thunk_to_import: dict[int, int] = {}
    for insn, _ in instructions:
        if insn.mnemonic != "jmp" or not insn.operands or insn.operands[0].type != X86_OP_MEM:
            continue
        mem = insn.operands[0].mem
        if mem.base == X86_REG_RIP:
            slot = insn.address + insn.size + mem.disp
            if slot in imports:
                thunk_to_import[insn.address] = slot

    # Probe executable bytes outside pdata-covered functions for exact
    # E8/FF15/FF25 encodings and decode each candidate offset. These are weaker
    # candidates: byte alignment alone cannot establish a live instruction
    # boundary. This includes unprotected .text gaps and protected sections.
    uses: dict[str, list[tuple[int, str, int, tuple[int, int] | None]]] = defaultdict(list)
    packed_candidates = []
    packed_thunks = {}
    for start, _end, name, executable in sections:
        if not executable:
            continue
        pe_section = next(s for s in pe.sections if image_base + s.VirtualAddress == start)
        blob = raw[pe_section.PointerToRawData:pe_section.PointerToRawData + pe_section.SizeOfRawData]
        covered = [(begin, end) for begin, end in pdata if start <= begin < end <= _end]
        covered_index = 0
        for offset in range(len(blob)):
            va = start + offset
            while covered_index < len(covered) and va >= covered[covered_index][1]:
                covered_index += 1
            if (covered_index < len(covered) and
                    covered[covered_index][0] <= va < covered[covered_index][1]):
                continue
            if blob[offset] == 0xE8 and offset + 5 <= len(blob):
                insn = next(md.disasm(blob[offset:offset + 5], va, count=1), None)
                if insn and insn.mnemonic == "call" and insn.size == 5 and insn.operands[0].type == X86_OP_IMM:
                    packed_candidates.append((insn, name, insn.operands[0].imm))
            elif blob[offset] == 0xFF and offset + 6 <= len(blob) and blob[offset + 1] in (0x15, 0x25):
                insn = next(md.disasm(blob[offset:offset + 6], va, count=1), None)
                if not insn or insn.size != 6 or not insn.operands or insn.operands[0].type != X86_OP_MEM:
                    continue
                mem = insn.operands[0].mem
                if mem.base != X86_REG_RIP:
                    continue
                slot = va + insn.size + mem.disp
                if slot in imports and insn.mnemonic == "jmp":
                    packed_thunks[va] = slot
                elif slot in focused_iat and insn.mnemonic == "call":
                    name_import, _dll = imports[slot]
                    uses[name_import].append((va, f"{insn.mnemonic} {insn.op_str} [candidate in {name}; no pdata]", slot, None))
    thunk_to_import.update(packed_thunks)
    for insn, section_name, target in packed_candidates:
        slot = thunk_to_import.get(target)
        if slot in imports:
            name_import, _dll = imports[slot]
            if name_import in FOCUS:
                uses[name_import].append((insn.address, f"call {insn.op_str} => thunk {hx(target)} [candidate in {section_name}; no pdata]", slot, None))

    direct_edges = []
    iat_data_refs: dict[str, list[tuple[int, str, tuple[int, int] | None]]] = defaultdict(list)
    for insn, section_name in instructions:
        f = function_for(insn.address)
        function = f
        text = f"{insn.mnemonic} {insn.op_str}".strip()
        if insn.group(CS_GRP_CALL):
            op = insn.operands[0] if insn.operands else None
            if op and op.type == X86_OP_IMM:
                target = op.imm
                direct_edges.append((insn.address, target, function, text))
                slot = thunk_to_import.get(target)
                if slot is not None:
                    name, _dll = imports[slot]
                    uses[name].append((insn.address, text + f" => thunk {hx(target)}", slot, function))
            elif op and op.type == X86_OP_MEM and op.mem.base == X86_REG_RIP:
                slot = insn.address + insn.size + op.mem.disp
                if slot in focused_iat:
                    name, _dll = imports[slot]
                    uses[name].append((insn.address, text, slot, function))
        # Also list exact RIP-relative data/address references to the focus IAT.
        for op in insn.operands:
            if op.type == X86_OP_MEM and op.mem.base == X86_REG_RIP:
                target = insn.address + insn.size + op.mem.disp
                if target in focused_iat:
                    name, _dll = imports[target]
                    iat_data_refs[name].append((insn.address, text, function))

    # Map direct callers of each IAT-using function, resolving thunk targets.
    functions_by_import = defaultdict(set)
    for name, sites in uses.items():
        for _site, _text, _slot, fn in sites:
            if fn:
                functions_by_import[name].add(fn[0])
    caller_rows = defaultdict(list)
    for site, target, caller_fn, text in direct_edges:
        resolved = thunk_to_import.get(target)
        if resolved is not None:
            continue
        target_fn = function_for(target)
        if target_fn:
            for name, funcs in functions_by_import.items():
                if target_fn[0] in funcs:
                    caller_rows[name].append((site, target, caller_fn, text, target_fn))

    relevant_functions = {0x140018400, 0x140009B0C}
    relevant_direct_refs = []
    for site, target, caller_fn, text in direct_edges:
        target_fn = function_for(target)
        if target_fn and target_fn[0] in relevant_functions:
            relevant_direct_refs.append((site, target, caller_fn, text, "pdata instruction"))
    for insn, section_name, target in packed_candidates:
        target_fn = function_for(target)
        if target_fn and target_fn[0] in relevant_functions:
            relevant_direct_refs.append((insn.address, target, None,
                                         f"call {insn.op_str}", f"byte candidate in {section_name}; no caller pdata"))

    print(f"PE: {pe_path.name} ({pe_path.stat().st_size} bytes)")
    print(f"SHA256: {hashlib.sha256(raw).hexdigest()}")
    print(f"ImageBase: {hx(image_base)}  Machine: 0x{pe.FILE_HEADER.Machine:04X}")
    print("Sections:")
    for start, end, name, executable in sections:
        print(f"  {name:10} {hx(start)}..{hx(end)} executable={executable}")
    print("\nFocused IAT imports:")
    for slot, (name, dll) in sorted(focused_iat.items()):
        print(f"  {name:24} slot={hx(slot)} dll={dll}")
    for name in FOCUS:
        print(f"\n[{name}] direct import call sites ({len(uses[name])}):")
        for site, text, slot, fn in sorted(uses[name]):
            print(f"  site={hx(site)} fn={hx(fn[0]) if fn else 'NO_PDATA'}..{hx(fn[1]) if fn else '—'} "
                  f"slot={hx(slot)} insn={text}")
        print(f"[{name}] RIP-relative IAT references (including non-call setup) ({len(iat_data_refs[name])}):")
        for site, text, fn in sorted(iat_data_refs[name]):
            print(f"  site={hx(site)} fn={hx(fn[0]) if fn else 'NO_PDATA'} insn={text}")
        print(f"[{name}] direct callers of IAT-using functions ({len(caller_rows[name])}):")
        for site, target, caller_fn, text, target_fn in sorted(caller_rows[name]):
            print(f"  site={hx(site)} caller={hx(caller_fn[0]) if caller_fn else 'NO_PDATA'} "
                  f"target={hx(target)} target_fn={hx(target_fn[0])}..{hx(target_fn[1])} insn={text}")

    print("\nDirect-call candidates into relevant IAT-using functions:")
    for site, target, caller_fn, text, provenance in sorted(relevant_direct_refs):
        target_fn = function_for(target)
        print(f"  site={hx(site)} caller={hx(caller_fn[0]) if caller_fn else 'NO_PDATA'} "
              f"target={hx(target)} target_fn={hx(target_fn[0]) if target_fn else 'NO_PDATA'} "
              f"provenance={provenance} insn={text}")
    print(f"  non-pdata executable E8 byte candidates decoded: {len(packed_candidates)}")
    print(f"  non-pdata RIP-relative IAT call candidates: {sum(1 for name in FOCUS for row in uses[name] if 'no pdata' in row[1])}")

    print("\nKnown function windows:")
    for va in (0x140018492, 0x1400184AF, 0x140009BDF, 0x140018589, 0x140018607, 0x14001869F):
        f = function_for(va)
        print(f"  {hx(va)} -> {hx(f[0])}..{hx(f[1])}" if f else f"  {hx(va)} -> NO_PDATA")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
