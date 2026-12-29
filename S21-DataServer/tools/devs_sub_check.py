#!/usr/bin/env python3
# C 类真帧对拍：按 DEVS 帧长逐帧切开入站 GS->，看真实 sub(pkt[6]) 是否落在重写版注册的 sub 集合里。
# 关键坑：coalesced 大读会把多帧拼在一行，整行当一帧解析 => 只数到首帧、结论全错。必须按 pkt[1..4] 的
#         int32LE total-length 逐帧走。DEVS 帧: [0]=0x38 [1..4]=len(LE) [5]=F9 [6]=sub [8]=head。
# 用法: python devs_sub_check.py [path...]  (默认扫仓库里两份 _cut_proxy.log)
import re, struct, sys, os
from collections import defaultdict, Counter

# 重写版各 head 实际注册的 sub（来自 gap_reconcile 的注册表；改代码后请同步这里，或改成动态读取）
REG = {0x24:{0x00}, 0x26:{0x00,0x30}, 0x6F:{0x00,0x01}, 0xE5:{0x00,0x01,0x02,0x03},
       0xF0:{0x00,0x01}, 0xF1:{0x00,0x01,0xF2,0xF9}}   # 0x26/0x30 存盘侧 2026-09-12 补

def devs_frames(b):
    i, out = 0, []
    while i < len(b) - 9:
        if b[i] != 0x38:
            i += 1; continue
        ln = struct.unpack_from('<I', b, i+1)[0]
        if ln < 10 or ln > 60000:
            i += 1; continue
        out.append((b[i+8], b[i+6]))       # (head, sub)
        i += ln
    return out

def main(paths):
    gs = defaultdict(Counter)
    for fn in paths:
        for ln in open(fn, encoding='utf-8', errors='replace'):
            m = re.search(r'\] GS-> (\d+) ([0-9a-fA-F]+)', ln)
            if not m: continue
            try: b = bytes.fromhex(m.group(2))
            except ValueError: continue
            for h, s in devs_frames(b):
                if h in REG: gs[h][s] += 1
    print('head  真帧入站 sub:次数                注册sub                     定案')
    for h in sorted(REG):
        d = gs.get(h, Counter()); seen = {s for s in d if s is not None}; miss = seen - REG[h]
        v = '会丢帧' if miss else ('等价' if d else '无入站样本')
        items = ', '.join(f'0x{s:02X}:{n}' for s, n in sorted(d.items())) if d else '无'
        print(f'0x{h:02X}  {items:<34} {sorted(hex(x) for x in REG[h])!s:<26} {v}' +
              ('  漏'+str([hex(x) for x in sorted(miss)]) if miss else ''))

if __name__ == '__main__':
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    args = sys.argv[1:] or [
        os.path.join(root, '.bak_整理前_20260911_182804', 'live_test', '_cut_proxy.log'),
        os.path.join(root, 'S21', '_s21_re', 'live_test', '_cut_proxy.log'),
    ]
    main([a for a in args if os.path.exists(a)])
