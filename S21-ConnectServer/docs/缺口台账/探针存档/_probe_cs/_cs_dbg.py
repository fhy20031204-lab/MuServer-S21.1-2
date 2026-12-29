import pefile, capstone, sys
path = 'dump/ConnectServerU.exe'
pe = pefile.PE(path, fast_load=False)
d = open(path, 'rb').read()
base = pe.OPTIONAL_HEADER.ImageBase
print('imagebase', hex(base))
iat = {}
for e in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
    for imp in e.imports:
        nm = imp.name.decode() if imp.name else 'ord%d' % imp.ordinal
        iat[imp.address] = e.dll.decode() + '!' + nm
for k, v in iat.items():
    if 'CreateFile' in v or 'PrivateProfile' in v or 'ReadFile' in v:
        print(hex(k), hex(k - base), v)

SECS = [(s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]
def off(rva):
    for va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
o = off(0xED70)
print('\n--- sub_14000ED70 反汇编前 40 条 ---')
for i, ins in enumerate(md.disasm(d[o:o+240], 0xED70)):
    tg = ''
    for op in ins.operands:
        if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
            tg = '   ; -> %#x' % (ins.address + ins.size + op.mem.disp)
            tg += '  = ' + iat.get(ins.address + ins.size + op.mem.disp, '?')
    print('%#08x %-28s %s%s' % (ins.address, ins.mnemonic + ' ' + ins.op_str, '', tg))
    if i > 40:
        break
