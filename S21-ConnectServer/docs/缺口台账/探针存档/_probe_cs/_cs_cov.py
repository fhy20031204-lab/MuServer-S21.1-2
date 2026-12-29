import struct, pefile

for path in ['dump/ConnectServerU.exe', 'dump/unpacked_ConnectServer.exe']:
    d = open(path, 'rb').read()
    pe = pefile.PE(path, fast_load=False)
    SECS = [(s.Name.rstrip(b'\x00').decode() or '?', s.VirtualAddress, s.PointerToRawData, s.SizeOfRawData) for s in pe.sections]
    LO, HI = 0x19000, 0x22000  # .rdata 窗口
    print('===', path)
    tot = 0
    for n, va, rp, rs in SECS:
        if n in ('.rsrc', '.idata', '.rdata'):
            continue
        blob = d[rp:rp + rs]
        c = 0
        for i in range(len(blob) - 4):
            disp = struct.unpack_from('<i', blob, i)[0]
            t = va + i + 4 + disp
            if LO <= t < HI:
                c += 1
        exp = len(blob) * (HI - LO) / 4294967296.0
        print('  %-9s size=%#10x  指向 .rdata 的 disp 命中=%6d  随机期望≈%.1f  倍数≈%.2f'
              % (n, len(blob), c, exp, c / exp if exp else 0))
        tot += c
