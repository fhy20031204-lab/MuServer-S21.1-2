import struct, pefile

path = 'dump/ConnectServerU.exe'
d = open(path, 'rb').read()
pe = pefile.PE(path, fast_load=False)
base = pe.OPTIONAL_HEADER.ImageBase
SECS = [(s.Name.rstrip(b'\x00').decode() or 'sec', s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]

iat = {}
for e in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
    for imp in e.imports:
        nm = imp.name.decode() if imp.name else 'ord%d' % imp.ordinal
        iat[imp.address - base] = e.dll.decode() + '!' + nm

want = {}
for rva, nm in iat.items():
    if any(k in nm for k in ('PrivateProfile', 'WSAStartup', 'CreateFileA', 'ReadFile',
                             'DialogBoxParam', 'GetMessage')):
        want[rva] = nm

# 字节级: FF 15 disp32  (call qword ptr [rip+disp])
hits = {rva: [] for rva in want}
for name, va, rp, rs in SECS:
    blob = d[rp:rp + rs]
    for i in range(len(blob) - 6):
        if blob[i] == 0xFF and blob[i+1] == 0x15:
            disp = struct.unpack_from('<i', blob, i + 2)[0]
            r = va + i
            t = r + 6 + disp
            if t in hits:
                hits[t].append((r, name))

for rva in sorted(want):
    v = hits[rva]
    print('%-40s (%#x)  call 点 %d: %s' % (want[rva], rva, len(v),
          ' '.join('%#x[%s]' % x for x in v[:8])))
