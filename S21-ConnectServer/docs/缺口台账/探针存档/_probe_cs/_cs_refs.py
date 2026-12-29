import struct, sys

FILES = {'u': ('dump/ConnectServerU.exe', 0x5a1a00), 'un': ('dump/unpacked_ConnectServer.exe', 0x59b200)}
# 节映射 (RVA起始, rawptr, rawsize)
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

def load(f):
    return open(f,'rb').read()

def rva2off(f, rva):
    for va,rp,rs in SECS[f]:
        if va <= rva < va+rs: return rp + (rva-va)
    return None

def refs_in_range(f, rva_lo, rva_hi, pad=4):
    """扫描 [rva_lo, rva_hi) 区间内所有可能的 rip 相对引用, 允许 disp 后跟 0..pad 字节"""
    d = load(f); out = []
    for va,rp,rs in SECS[f]:
        for i in range(rp, rp+rs-4):
            r = va + (i-rp)
            if not (rva_lo <= r < rva_hi): continue
            disp = struct.unpack_from('<i', d, i)[0]
            for L in range(0, pad+1):
                tgt = r + 4 + L + disp
                out.append((r, L, tgt))
    return out

if __name__ == '__main__':
    f = {'u':'dump/ConnectServerU.exe','un':'dump/unpacked_ConnectServer.exe'}[sys.argv[1]]
    lo = int(sys.argv[2],16); hi = int(sys.argv[3],16)
    for r,L,t in refs_in_range(f, lo, hi):
        if 0x1000 <= t < 0x1450000:
            print('%#x (+%d) -> %#x' % (r, L, t))
