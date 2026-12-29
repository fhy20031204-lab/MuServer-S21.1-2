import struct, re, pefile

path = 'dump/ConnectServerU.exe'
d = open(path, 'rb').read()
pe = pefile.PE(path, fast_load=False)
base = pe.OPTIONAL_HEADER.ImageBase
SECS = [(s.Name.rstrip(b'\x00').decode() or '?', s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]

def r2o(rva):
    for n, va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

# 只对可执行段做 disp 扫描: 收集所有 rip 目标
targets = set()
for n, va, rp, rs in SECS:
    if n in ('.rsrc', '.idata'):
        continue
    blob = d[rp:rp + rs]
    for i in range(len(blob) - 4):
        disp = struct.unpack_from('<i', blob, i)[0]
        targets.add(va + i + 4 + disp)

# 枚举 .rdata 里的 C 串 (0x19000..0x22000)
lo, hi = 0x19000, 0x22000
o0, o1 = r2o(lo), r2o(hi - 1)
blob = d[o0:o1 + 1]
strs = []
for m in re.finditer(rb'[\x20-\x7e]{4,}\x00', blob):
    rva = lo + m.start()
    strs.append((rva, m.group()[:-1].decode('latin1')))

print('rdata 中 >=4 字符的 C 串:', len(strs))
ref = [s for s in strs if s[0] in targets]
print('被代码引用: %d (%.1f%%)   未被引用: %d' % (len(ref), 100.0 * len(ref) / len(strs), len(strs) - len(ref)))
print()
print('=== 未被引用的串（前 60）===')
n = 0
for rva, s in strs:
    if rva not in targets:
        print('  %#x  %r' % (rva, s))
        n += 1
        if n >= 60:
            break
