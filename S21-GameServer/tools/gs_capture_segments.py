#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 `gs_wire_proxy.py` 的采集件按 **TCP 段** 还原成时间线，用于定向采集的归因分析。

为什么需要：密文流里逐字节记录（`unframed-byte`）会淹死肉眼；而"哪个包是**我刚才那个动作**发的"
只能靠 **同方向的段边界 + 时间间隔** 判断。定向采集的规矩 = 一个动作之后原地静默若干秒，
于是"静默期只有心跳，动作后立刻冒出的包就是动作包"。

    python tools/gs_capture_segments.py docs/live_capture_定向采集_2026-09-19.json
    python tools/gs_capture_segments.py <file> --dir up --since 13:05 --gap 2.0 --hex 48
"""
import argparse
import datetime as dt
import io
import json
import sys
from collections import Counter

HEADS = {0x5A: '5A隧道', 0x59: '59隧道', 0x58: '58隧道', 0x5B: '5B隧道'}


def segments(records, gap_s):
    """把同一方向、时间差 < gap_s 的逐条记录粘回一个 TCP 段。"""
    out = []
    cur = None
    for f in records:
        t = dt.datetime.fromisoformat(f['at'])
        if cur is not None and (t - cur[0]).total_seconds() < gap_s:
            cur[1].append(bytes.fromhex(f['hex']))
        else:
            if cur is not None:
                out.append((cur[0], b''.join(cur[1])))
            cur = (t, [bytes.fromhex(f['hex'])])
    if cur is not None:
        out.append((cur[0], b''.join(cur[1])))
    return [(t, b) for t, b in out if b]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('capture')
    ap.add_argument('--dir', choices=('both', 'up', 'down'), default='both')
    ap.add_argument('--session', type=int, default=0, help='只看第 N 个会话（0 = 全部）')
    ap.add_argument('--since', default='', help='只看该时刻之后，格式 HH:MM 或 HH:MM:SS')
    ap.add_argument('--gap', type=float, default=0.01, help='粘段的时间窗口秒（默认 10ms）')
    ap.add_argument('--idle', type=float, default=6.0,
                    help='超过这个秒数的间隔打一行"静默"标记（定向采集靠它认动作）')
    ap.add_argument('--hex', type=int, default=32, help='每段展示多少字节 hex')
    args = ap.parse_args()

    with io.open(args.capture, encoding='utf-8') as handle:
        doc = json.load(handle)
    frames = doc['frames']

    sessions = [f for f in frames if f['dir'] == 'session']
    bounds = []
    for idx, f in enumerate(frames):
        note = f.get('note', '')
        if f['dir'] == 'session' and 'client=' in note:
            num = int(note.split('#')[1].split()[0])
            bounds.append((num, idx))
    bounds.append((None, len(frames)))
    chosen = None
    for i, (num, start) in enumerate(bounds[:-1]):
        if args.session in (0, num):
            chosen = (num, start, bounds[i + 1][1])
            break
    if chosen is None:
        print('找不到会话 #%s（现有：%s）' % (args.session, [n for n, _ in bounds if n]), file=sys.stderr)
        return 2
    num, start, stop = chosen
    if args.since:
        since = dt.datetime.strptime(args.since, '%H:%M:%S' if args.since.count(':') == 2 else '%H:%M')
    pool = frames[start:stop]

    want = {'both': ('client→gs', 'gs→client'),
            'up': ('client→gs',), 'down': ('gs→client',)}[args.dir]
    total = Counter()
    for direction in want:
        recs = [f for f in pool if f['dir'] == direction and f['size']]
        if args.since:
            recs = [f for f in recs if dt.datetime.fromisoformat(f['at']).time() >= since.time()]
        segs = segments(recs, args.gap)
        label = '上行 client→gs' if direction == 'client→gs' else '下行 gs→client'
        print('=== %s：会话 #%s，%d 段 / %d 字节 ===' % (label, num, len(segs), sum(len(b) for _, b in segs)))
        prev = None
        for t, b in segs:
            if prev is not None:
                d = (t - prev).total_seconds()
                if d >= args.idle:
                    print('    …… 静默 %.1fs ……' % d)
            tag = HEADS.get(b[0], 'C1~C4' if b[0] in (0xC1, 0xC2, 0xC3, 0xC4) else '其他')
            print('  %s  %-5s len=%-5d [%s]  %s%s'
                  % (t.strftime('%H:%M:%S.%f')[:-3], direction.split('→')[0], len(b), tag,
                     b[:args.hex].hex(' '), '…' if len(b) > args.hex else ''))
            prev = t
            total[tag] += len(b)
    print('按首字节形态累计：', dict(total))
    return 0


if __name__ == '__main__':
    sys.exit(main())
