import json, glob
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

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))
starts = sorted(int(a, 16) - base for a in db)

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
tgts = {0x19098: 'GetFileSize', 0x190a0: 'ReadFile', 0x19080: 'CreateFileA',
        0x19160: 'GetPrivateProfileStringA', 0x19158: 'GetPrivateProfileIntA'}
hits = {}
for s in starts:
    o = off(s)
    if o is None:
        continue
    for ins in md.disasm(d[o:o+1500], s):
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                t = ins.address + ins.size + op.mem.disp
                if t in tgts:
                    hits.setdefault(tgts[t], set()).add(ins.address)
        if ins.mnemonic == 'ret':
            break
        if ins.address - s > 800:
            break
for k in ['GetFileSize', 'ReadFile', 'CreateFileA', 'GetPrivateProfileStringA', 'GetPrivateProfileIntA']:
    v = sorted(hits.get(k, []))
    print('%-26s %d 处: %s' % (k, len(v), ' '.join(hex(x) for x in v)))
