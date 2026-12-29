import struct, json, glob, collections
import capstone

f = 'dump/ConnectServerU.exe'
d = open(f, 'rb').read()
SECS = [(0x1000,0x1000,0x1727f),(0x19000,0x19000,0x90bc),(0x23000,0x23000,0x508a00),
        (0x73e000,0x52ba00,0x1644),(0x740000,0x52da00,0x4b088),(0x78c000,0x579a00,0x1ac),
        (0x78d000,0x57aa00,0x1000),(0x78e000,0x57ba00,0x25a00),(0x7b4000,0x5a1a00,0x79e000),
        (0xf52000,0xd3fa00,0x4f5000),(0x1447000,0x1234a00,0x2000)]
NUL = b'\x00'

def o(rva):
    for va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

def cstr(rva):
    p = o(rva); e = d.index(NUL, p); return d[p:e].decode('latin1')

# 解析导入表, 建立 IAT->名字 映射
iat = {}
rva = 0x1447640
while True:
    oft, ts, fc, name_rva, ft = struct.unpack_from('<IIIII', d, o(rva))
    if name_rva == 0:
        break
    dll = cstr(name_rva)
    if oft:
        q, qf = oft, ft
        i = 0
        while True:
            v = struct.unpack_from('<Q', d, o(q))[0]
            if v == 0:
                break
            nm = 'ord#%d' % (v & 0xffff) if v & (1 << 63) else cstr((v & 0x7fffffff) + 2)
            iat[qf + i * 8] = dll + '!' + nm
            q += 8; qf += 8; i += 1
    rva += 20

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))
starts = sorted(int(a, 16) - 0x140000000 for a in db)

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
calls = collections.Counter()
for s in starts:
    off = o(s)
    if off is None:
        continue
    for ins in md.disasm(d[off:off+2000], s):
        if ins.mnemonic in ('call', 'jmp'):
            for op in ins.operands:
                if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                    tgt = ins.address + ins.size + op.mem.disp
                    if tgt in iat:
                        calls[iat[tgt]] += 1
        if ins.mnemonic == 'ret':
            break
        if ins.address - s > 900:
            break

print('=== 被实际调用的导入 (共 %d 个不同 API) ===' % len(calls))
for k, v in calls.most_common(200):
    print('%4d  %s' % (v, k))
print()
never = [n for n in iat.values() if n not in calls]
print('=== 导入但零调用的 API (%d 个) ===' % len(never))
print(', '.join(sorted(never)))
