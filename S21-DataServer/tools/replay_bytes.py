# -*- coding: utf-8 -*-
"""
replay_bytes.py — 从回放对拍结果中提取【差异字节的实际值】，便于直接修正

replay_diff.py 只报告"哪些偏移不同"，本工具进一步打印这些偏移的
【原版值 vs 重写值】，并可用 grep 关键字过滤（如 0x04）。

用法:
    python replay_bytes.py <代理日志> [--head 0x04] [--sub 0x00] [--port-orig 55962]
                           [--port-rw 55961] [--max-offsets 60]
"""
import io
import os
import re
import socket
import sys
import time
from collections import Counter

HDR = 0x38


def parse_proxy_log(path):
    out = []
    pat = re.compile(r"^(GS|ORIG|MIRROR)->\s+(\d+)\s+([0-9a-fA-F]+)\s*$")
    with io.open(path, "r", encoding="utf-8", errors="ignore") as f:
        for line in f:
            m = pat.match(line.strip())
            if not m:
                continue
            try:
                b = bytes.fromhex(m.group(3))
            except ValueError:
                continue
            if len(b) >= 10:
                out.append((m.group(1), b))
    return out


def split_frames(blob):
    frames, i, n = [], 0, len(blob)
    while i < n:
        if blob[i] != HDR:
            i += 1
            continue
        if i + 10 > n:
            break
        total = int.from_bytes(blob[i + 1:i + 5], "little")
        if total < 10 or i + total > n:
            i += 1
            continue
        frames.append(blob[i:i + total])
        i += total
    return frames


def recv_frames(sock, per_wait, quiet_wait):
    sock.settimeout(per_wait)
    buf = b""
    last = time.time()
    while True:
        try:
            chunk = sock.recv(65536)
            if not chunk:
                break
            buf += chunk
            last = time.time()
        except socket.timeout:
            if time.time() - last >= quiet_wait:
                break
        except OSError:
            break
    return split_frames(buf)


def replay(requests, port, per_wait=0.25, quiet_wait=1.5):
    result = []
    sock = socket.create_connection(("127.0.0.1", port), timeout=5)
    sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    try:
        for req in requests:
            try:
                sock.sendall(req)
            except OSError:
                break
            result.append(recv_frames(sock, per_wait, quiet_wait))
    finally:
        try:
            sock.close()
        except OSError:
            pass
    return result


def hexdump_diff(a, b, offs, ctx=3):
    """打印差异偏移附近的"原版 vs 重写"字节对照。"""
    out = []
    for off in offs:
        lo = max(0, off - ctx)
        hi = off + ctx + 1
        oa = a[lo:hi].hex(" ") if lo < len(a) else ""
        ob = b[lo:hi].hex(" ") if lo < len(b) else ""
        va = "0x%02X" % a[off] if off < len(a) else ".."
        vb = "0x%02X" % b[off] if off < len(b) else ".."
        out.append("      [%5d] 原版=%s 重写=%s   ctx[%d..%d] 原=%s | 重=%s"
                   % (off, va, vb, lo, hi - 1, oa, ob))
    return out


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    log_path = sys.argv[1]
    argv = sys.argv[2:]

    def opt(name, default=None):
        return argv[argv.index(name) + 1] if name in argv else default

    port_orig = int(opt("--port-orig", "55962"))
    port_rw = int(opt("--port-rw", "55961"))
    want_head = int(opt("--head"), 16) if opt("--head") else None
    want_sub = int(opt("--sub"), 16) if opt("--sub") else None
    max_offsets = int(opt("--max-offsets", "60"))

    entries = parse_proxy_log(log_path)
    requests = [b for (t, b) in entries if t == "GS"]
    print("GS 请求 %d 条；回放中..." % len(requests), flush=True)

    r_orig = replay(requests, port_orig)
    r_rw = replay(requests, port_rw)
    print("回放完成，开始比对...\n")

    for i in range(len(requests)):
        a = r_orig[i] if i < len(r_orig) else []
        b = r_rw[i] if i < len(r_rw) else []
        ca = Counter("%d/%d/%d" % (x[8], x[6], len(x)) for x in a)
        cb = Counter("%d/%d/%d" % (x[8], x[6], len(x)) for x in b)
        msgs = []
        for k in sorted(set(ca) | set(cb)):
            if ca.get(k, 0) == cb.get(k, 0):
                continue
            h, s, ln = (int(v) for v in k.split("/"))
            if want_head is not None and h != want_head:
                continue
            if want_sub is not None and s != want_sub:
                continue
            msgs.append("    签名 0x%02X/0x%02X len=%d  原版 x%d  重写 x%d"
                        % (h, s, ln, ca.get(k, 0), cb.get(k, 0)))
        # 内容差异
        for k in sorted(set(ca) & set(cb)):
            if ca[k] != cb[k]:
                continue
            h, s, ln = (int(v) for v in k.split("/"))
            if want_head is not None and h != want_head:
                continue
            if want_sub is not None and s != want_sub:
                continue
            fa = [x for x in a if (x[8], x[6], len(x)) == (h, s, ln)]
            fb = [x for x in b if (x[8], x[6], len(x)) == (h, s, ln)]
            for j in range(min(len(fa), len(fb))):
                x, y = fa[j], fb[j]
                if x == y:
                    continue
                d = [q for q in range(min(len(x), len(y))) if x[q] != y[q]]
                msgs.append("    内容差异 0x%02X/0x%02X len=%d  差异 %d 处"
                            % (h, s, ln, len(d)))
                msgs.extend(hexdump_diff(x, y, d[:max_offsets]))
                break
        if msgs:
            print("--- 请求 #%d  0x%02X/0x%02X len=%d" % (i, requests[i][8], requests[i][6], len(requests[i])))
            print("    请求 hex: %s" % requests[i][:64].hex())
            for m in msgs:
                print(m)
            print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
