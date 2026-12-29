import sys, struct, json, glob
import capstone

f = 'dump/ConnectServerU.exe'
d = open(f, 'rb').read()
SECS = [(0x1000,0x1000,0x1727f),(0x19000,0x19000,0x90bc),(0x23000,0x23000,0x508a00),
   (0x73e000,0x52ba00,0x1644),(0x740000,0x52da00,0x4b088),(0x78c000,0x579a00,0x1ac),
   (0x78d000,0x57aa00,0x1000),(0x78e000,0x57ba00,0x25a00),(0x7b4000,0x5a1a00,0x79e000),
   (0xf52000,0xd3fa00,0x4f5000),(0x1447000,0x1234a00,0x2000)]

def rva2off(rva):
    for va,rp,rs in SECS:
        if va <= rva < va+rs: return rp+(rva-va)
    return None

db = {}
for fq in sorted(glob.glob('ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    db.update(json.load(open(fq, encoding='utf-8')))

starts = sorted(int(a,16)-0x140000000 for a in db if 0x1000 <= int(a,16)-0x140000000 < 0x1827f)
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64); md.detail = True

seen = {}
for s in starts:
    off = rva2off(s)
    if off is None: continue
    chunk = d[off:off+3000]
    for ins in md.disasm(chunk, s):
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                tgt = ins.address + ins.size + op.mem.disp
                seen.setdefault(tgt, set()).add((ins.address, ins.mnemonic, ins.op_str))
        if ins.mnemonic in ('ret',) or (ins.mnemonic == 'jmp' and 'rip' not in ins.op_str):
            break
        if ins.address - s > 1200: break

lo, hi = int(sys.argv[1],16), int(sys.argv[2],16)
sel = {t:v for t,v in seen.items() if lo <= t < hi}
print('已知函数入口数:', len(starts), ' 不同 rip 目标数:', len(seen))
print('窗口内目标数:', len(sel))
for t in sorted(sel):
    addrs = sorted(sel[t])
    print('%#x  被 %d 处引用: %s' % (t, len(addrs), ' '.join('%#x(%s %s)'%a for a in addrs[:6])))
