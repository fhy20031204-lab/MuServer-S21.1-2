import json, glob, re, sys

pat = re.compile(sys.argv[1], re.I)
maxhits = int(sys.argv[2]) if len(sys.argv) > 2 else 40
hits = 0
for fp in sorted(glob.glob('E:/MU单机/S20S21服务端逆向/ida_pseudo/ConnectServer_pseudo/shard_*.json')):
    for addr, code in json.load(open(fp, encoding='utf-8')).items():
        a = int(addr, 16) if addr.lower().startswith('0x') else int(addr)
        if a >= 0x140100000:
            continue  # business layer only
        for i, line in enumerate(code.splitlines(), 1):
            if pat.search(line):
                print(f"{fp.split('/')[-1]} 0x{a:X} L{i}: {line.strip()[:200]}")
                hits += 1
                if hits >= maxhits:
                    sys.exit(0)
if hits == 0:
    print("(no hit)")
