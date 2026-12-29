import struct, pefile
d = open('dump/ConnectServerU.exe', 'rb').read()
pe = pefile.PE('dump/ConnectServerU.exe', fast_load=False)
SECS = [(s.Name.rstrip(b'\x00').decode() or '?', s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]
T = {0x1C590: 'WSAStartup() failed...', 0x1C580: 'ServerList.dat', 0x1C2B8: '.\\ConnectServer.ini',
     0x1C490: 'Version', 0x1C498: 'version.dat', 0x1C4A8: 'VersionFile'}
for n, va, rp, rs in SECS:
    if n in ('.rsrc', '.idata'):
        continue
    blob = d[rp:rp + rs]
    found = {}
    for i in range(len(blob) - 4):
        disp = struct.unpack_from('<i', blob, i)[0]
        t = va + i + 4 + disp
        if t in T:
            found.setdefault(t, []).append(va + i - 3)
    for t, v in sorted(found.items()):
        print('%-9s %-24s (%#x) <- %s' % (n, T[t], t, ' '.join('%#x' % x for x in v[:8])))
