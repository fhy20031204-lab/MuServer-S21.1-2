import sys, struct
import capstone

F = {'u': 'dump/ConnectServerU.exe', 'un': 'dump/unpacked_ConnectServer.exe'}
SECS = {
 'dump/ConnectServerU.exe': [(0x1000,0x1000,0x1727f),(0x19000,0x19000,0x90bc),(0x23000,0x23000,0x508a00),
   (0x73e000,0x52ba00,0x1644),(0x740000,0x52da00,0x4b088),(0x78c000,0x579a00,0x1ac),
   (0x78d000,0x57aa00,0x1000),(0x78e000,0x57ba00,0x25a00),(0x7b4000,0x5a1a00,0x79e000),
   (0xf52000,0xd3fa00,0x4f5000),(0x1447000,0x1234a00,0x2000)],
 'dump/unpacked_ConnectServer.exe': [(0x1000,0x400,0x17400),(0x19000,0x17800,0x8400),(0x23000,0x1fc00,0x508a00),
   (0x73e000,0x528600,0x1800),(0x740000,0x529e00,0x4b200),(0x78c000,0x575000,0x200),
   (0x78d000,0x575200,0x600),(0x78e000,0x575800,0x25a00),(0x7b4000,0x59b200,0x79e000),
   (0xf52000,0xd39200,0x4f5000),(0x1447000,0x122e200,0x1600)],
}

def xrefs(key, secidx=0):
    f = F[key]; d = open(f,'rb').read()
    va, rp, rs = SECS[f][secidx]
    code = d[rp:rp+rs]
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
    md.detail = True
    out = []
    for ins in md.disasm(code, va):
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                tgt = ins.address + ins.size + op.mem.disp
                out.append((ins.address, tgt, ins.mnemonic, ins.op_str, ins.size))
        if ins.address > va + rs - 16:
            break
    return out

if __name__ == '__main__':
    key = sys.argv[1]
    lo = int(sys.argv[2], 16); hi = int(sys.argv[3], 16)
    sec = int(sys.argv[4]) if len(sys.argv) > 4 else 0
    xs = xrefs(key, sec)
    print('总 rip 引用指令数:', len(xs))
    sel = [(a,t,m,o) for (a,t,m,o,s) in xs if lo <= t < hi]
    print('落在 %#x..%#x 的引用: %d' % (lo,hi,len(sel)))
    for (a,t,m,o,s) in sel:
        print('  %#010x -> %#x   %s %s' % (a,t,m,o))
