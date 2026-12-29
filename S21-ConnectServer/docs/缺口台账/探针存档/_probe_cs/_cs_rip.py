import struct, sys

d = open('dump/unpacked_ConnectServer.exe', 'rb').read()
secs = [(0x1000, 0x400, 0x17400), (0x19000, 0x17800, 0x8400), (0x23000, 0x1fc00, 0x508a00),
        (0x73e000, 0x528600, 0x1800), (0x740000, 0x529e00, 0x4b200), (0x78c000, 0x575000, 0x200),
        (0x78d000, 0x575200, 0x600), (0x78e000, 0x575800, 0x25a00)]

targets = {'ConnectServer.ini': 0x1C2B8, 'CustomerName': 0x1C2D0, '1.05.91': 0x1C488,
           'Version': 0x1C490, 'version.dat': 0x1C498, 'VersionFile': 0x1C4A8,
           'ServerList.dat': 0x1C580, 'A8block_B9C8': 0x62B9C8}

def scan(va, rawptr, rawsize, targets):
    res = {}
    for i in range(rawptr, rawptr + rawsize - 4):
        disp = struct.unpack_from('<i', d, i)[0]
        tgt = va + (i - rawptr) + 4 + disp
        if tgt in targets.values():
            res.setdefault(tgt, []).append(va + (i - rawptr) - 4)
    return res

allhits = {}
for va, rp, rs in secs:
    h = scan(va, rp, rs, targets)
    for k, v in h.items():
        allhits.setdefault(k, []).extend(v)

inv = {v: k for k, v in targets.items()}
for tgt in targets.values():
    hits = allhits.get(tgt, [])
    print('%-18s 0x%-8X refs=%d %s' % (inv[tgt], tgt, len(hits),
          ' '.join(hex(x) for x in sorted(set(hits))[:12])))
