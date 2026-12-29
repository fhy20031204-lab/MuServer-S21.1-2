import json, glob, collections
import capstone, pefile

path = 'dump/ConnectServerU.exe'
d = open(path, 'rb').read()
pe = pefile.PE(path, fast_load=False)
base = pe.OPTIONAL_HEADER.ImageBase
SECS = [(s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]

def off(rva):
    for va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

iat = {}
for e in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
    for imp in e.imports:
        nm = imp.name.decode() if imp.name else 'ord%d' % imp.ordinal
        iat[imp.address - base] = e.dll.decode() + '!' + nm

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))
starts = sorted(int(a, 16) - base for a in db)

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
calls = collections.Counter()
sites = {}
for i, s in enumerate(starts):
    o = off(s)
    if o is None:
        continue
    end = starts[i + 1] if i + 1 < len(starts) else s + 400
    ln = max(16, min(end - s, 6000))
    for ins in md.disasm(d[o:o+ln], s):
        if ins.mnemonic in ('call', 'jmp'):
            for op in ins.operands:
                if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                    t = ins.address + ins.size + op.mem.disp
                    if t in iat:
                        calls[iat[t]] += 1
                        sites.setdefault(iat[t], []).append(ins.address)

print('=== 关键 API ===')
for k in ['kernel32.dll!CreateFileA', 'kernel32.dll!ReadFile', 'kernel32.dll!GetFileSize',
          'kernel32.dll!GetPrivateProfileStringA', 'kernel32.dll!GetPrivateProfileIntA',
          'kernel32.dll!WriteFile', 'kernel32.dll!SetFilePointer']:
    print('%-40s %d 处 %s' % (k, calls.get(k, 0), ' '.join(hex(x) for x in sites.get(k, [])[:10])))
print()
never = sorted(set(iat.values()) - set(calls))
print('零调用导入 %d 个:' % len(never))
for n in never:
    print('   ', n)
