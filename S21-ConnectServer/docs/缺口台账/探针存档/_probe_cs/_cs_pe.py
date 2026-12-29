import struct, sys, os

p = sys.argv[1] if len(sys.argv) > 1 else 'dump/ConnectServerU.exe'
data = open(p, 'rb').read()
print('file', p, 'size', hex(len(data)))

e_lfanew = struct.unpack_from('<I', data, 0x3C)[0]
assert data[e_lfanew:e_lfanew+4] == b'PE\x00\x00'
coff = e_lfanew + 4
nsec, = struct.unpack_from('<H', data, coff + 2)
optsz, = struct.unpack_from('<H', data, coff + 16)
opt = coff + 20
magic, = struct.unpack_from('<H', data, opt)
image_base = struct.unpack_from('<Q', data, opt + 24)[0] if magic == 0x20b else struct.unpack_from('<I', data, opt + 28)[0]
print('nsec', nsec, 'optsz', optsz, 'magic', hex(magic), 'imagebase', hex(image_base), 'sizeopt', struct.unpack_from('<I', data, opt+60)[0])
sec = opt + optsz
print('%-10s %-10s %-10s %-10s %-10s %-10s' % ('name', 'vaddr', 'vsize', 'rawptr', 'rawsize', 'chars'))
sections = []
for i in range(nsec):
    o = sec + i*40
    name = data[o:o+8].rstrip(b'\x00').decode('latin1')
    vsize, vaddr, rawsize, rawptr = struct.unpack_from('<IIII', data, o+8)
    chars, = struct.unpack_from('<I', data, o+36)
    sections.append((name, vaddr, vsize, rawptr, rawsize, chars))
    print('%-10s %-10x %-10x %-10x %-10x %-10x' % (name, vaddr, vsize, rawptr, rawsize, chars))

def rva2off(rva):
    for name, vaddr, vsize, rawptr, rawsize, chars in sections:
        if vaddr <= rva < vaddr + max(vsize, rawsize):
            delta = rva - vaddr
            if delta < rawsize:
                return name, rawptr + delta, delta, vsize, rawsize
            return name, None, delta, vsize, rawsize
    return None, None, None, None, None

print()
for rva in [0x62B9C8, 0x62B9D8, 0x62B9E0, 0x62B9F8, 0x62BA08, 0x62BA10, 0x62BA20,
            0x62BA30, 0x62BA40, 0x62BA50, 0x62BA60, 0x62BA70, 0x62BA74]:
    nm, off, delta, vs, rs = rva2off(rva)
    if off is None:
        print(hex(rva), '-> section', nm, 'delta', hex(delta), 'NOT IN RAW (vsize %x rawsize %x)' % (vs, rs))
    else:
        b = data[off:off+16]
        print(hex(rva), '->', nm, 'off', hex(off), 'delta', hex(delta), 'bytes=', b.hex(' '))
