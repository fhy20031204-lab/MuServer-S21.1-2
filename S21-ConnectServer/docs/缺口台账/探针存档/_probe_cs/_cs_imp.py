import struct
d = open('dump/unpacked_ConnectServer.exe', 'rb').read()
SECS = [(0x1000,0x400,0x17400),(0x19000,0x17800,0x8400),(0x23000,0x1fc00,0x508a00),
        (0x73e000,0x528600,0x1800),(0x740000,0x529e00,0x4b200),(0x78c000,0x575000,0x200),
        (0x78d000,0x575200,0x600),(0x78e000,0x575800,0x25a00),(0x7b4000,0x59b200,0x79e000),
        (0xf52000,0xd39200,0x4f5000),(0x1447000,0x122e200,0x1600)]
NUL = b'\x00'

def o(rva):
    for va, rp, rs in SECS:
        if va <= rva < va + rs:
            return rp + (rva - va)
    return None

def cstr(rva):
    p = o(rva)
    e = d.index(NUL, p)
    return d[p:e].decode('latin1')

rva = 0x1447640
names = []
while True:
    oft, ts, fc, name_rva, ft = struct.unpack_from('<IIIII', d, o(rva))
    if name_rva == 0:
        break
    dll = cstr(name_rva)
    fl = []
    if oft:
        q = oft
        while True:
            v = struct.unpack_from('<Q', d, o(q))[0]
            if v == 0:
                break
            if v & (1 << 63):
                fl.append('ord#%d' % (v & 0xffff))
            else:
                fl.append(cstr((v & 0x7fffffff) + 2))
            q += 8
    names.append((dll, fl))
    rva += 20

allf = []
for dll, fl in names:
    print(dll, len(fl), '个导入')
    allf += fl
print()
for k in ['PrivateProfile', 'CreateFile', 'ReadFile', 'WriteFile', 'CreateThread', 'VirtualProtect', 'LoadLibrary', 'GetProcAddress']:
    print(k, [x for x in allf if k.lower() in x.lower()])
print()
print('总导入函数数:', len(allf))
