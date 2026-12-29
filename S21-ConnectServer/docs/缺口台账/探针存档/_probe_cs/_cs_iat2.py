import collections, json, glob, sys
import pefile
import capstone

path = sys.argv[1] if len(sys.argv) > 1 else 'dump/ConnectServerU.exe'
pe = pefile.PE(path, fast_load=False)
d = open(path, 'rb').read()

iat = {}
for e in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
    dll = e.dll.decode()
    for imp in e.imports:
        nm = imp.name.decode() if imp.name else 'ord#%d' % imp.ordinal
        if imp.address:
            iat[imp.address - pe.OPTIONAL_HEADER.ImageBase] = dll + '!' + nm
print('IAT 条目:', len(iat))

SECS = [(s.VirtualAddress, s.PointerToRawData, s.Misc_VirtualSize if s.Misc_VirtualSize else s.SizeOfRawData,
         s.SizeOfRawData) for s in pe.sections]

def off(rva):
    for va, rp, vs, rs in SECS:
        if va <= rva < va + max(vs, rs):
            if rva - va < rs:
                return rp + (rva - va)
    return None

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))
starts = sorted(int(a, 16) - pe.OPTIONAL_HEADER.ImageBase for a in db)

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
calls = collections.Counter()
dead = 0
for s in starts:
    o = off(s)
    if o is None:
        dead += 1; continue
    for ins in md.disasm(d[o:o+2000], s):
        if ins.mnemonic in ('call', 'jmp'):
            for op in ins.operands:
                if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                    t = ins.address + ins.size + op.mem.disp
                    if t in iat:
                        calls[iat[t]] += 1
        if ins.mnemonic == 'ret':
            break
        if ins.address - s > 900:
            break

print('函数入口:', len(starts), ' 无法映射到文件的入口:', dead)
print()
print('=== 实际被调用的导入 (%d) ===' % len(calls))
for k, v in calls.most_common(300):
    print('%4d  %s' % (v, k))
print()
never = sorted(set(iat.values()) - set(calls))
print('=== 导入但零调用 (%d) ===' % len(never))
for n in never:
    print('   ', n)
