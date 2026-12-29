import sys, json, glob
import capstone

f = 'dump/ConnectServerU.exe'
d = open(f, 'rb').read()
SECS = [(0x1000,0x1000,0x1727f),(0x19000,0x19000,0x90bc),(0x23000,0x23000,0x508a00),
        (0x73e000,0x52ba00,0x1644),(0x740000,0x52da00,0x4b088),(0x78c000,0x579a00,0x1ac),
        (0x78d000,0x57aa00,0x1000),(0x78e000,0x57ba00,0x25a00),(0x7b4000,0x5a1a00,0x79e000),
        (0xf52000,0xd3fa00,0x4f5000),(0x1447000,0x1234a00,0x2000)]

def rva2off(rva):
    for va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))

lo_sec, hi_sec = int(sys.argv[1], 16), int(sys.argv[2], 16)
starts = sorted(int(a, 16) - 0x140000000 for a in db if lo_sec <= int(a, 16) - 0x140000000 < hi_sec)
print('该区间的函数入口数:', len(starts))

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True
tlo, thi = int(sys.argv[3], 16), int(sys.argv[4], 16)
hits = {}
n = 0
for s in starts:
    off = rva2off(s)
    if off is None:
        continue
    for ins in md.disasm(d[off:off+2000], s):
        n += 1
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                tgt = ins.address + ins.size + op.mem.disp
                if tlo <= tgt < thi:
                    hits.setdefault(tgt, set()).add((ins.address, ins.mnemonic, ins.op_str))
        if ins.mnemonic == 'ret':
            break
        if ins.address - s > 900:
            break
print('反汇编指令数:', n, ' 命中目标数:', len(hits))
for t in sorted(hits):
    print('%#x <- %s' % (t, ' '.join('%#x(%s %s)' % a for a in sorted(hits[t])[:5])))
