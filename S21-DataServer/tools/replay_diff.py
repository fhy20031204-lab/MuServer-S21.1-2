# -*- coding: utf-8 -*-
"""
replay_diff.py — DataServer 离线回放对拍（一次录制，无限次回归）

思路（借鉴 S20 ChatServer 的 OriginalCompatibilityProbe）：
  1. 从代理日志提取真实 GS 请求序列（一次录制）
  2. 顺序回放给【原版 DS】→ 录下全部响应帧
  3. 顺序回放给【重写版 DS】→ 录下全部响应帧
  4. 逐帧 diff → 输出差异报告（无需游戏客户端、无需玩家重登）

用法:
    python replay_diff.py <代理日志> [--port-orig 55962] [--port-rw 55961]
                          [--per-reply-wait 0.25] [--quiet-wait 1.5] [--out report.txt]

注意:
- DataServer 是**有状态**的，必须从第一条请求（GS 注册）开始按原顺序回放。
- 每发一条请求后等 per_reply_wait 收响应；连续 quiet_wait 无数据则认为该轮结束。
- 响应 = 该时刻服务端发回/推送的**全部完整帧**，按到达顺序记录。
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
    """从代理日志提取 [(tag, frame_bytes), ...]，保持时序。"""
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
    """把字节流切成帧列表（按 [1..4] 声明的长度推进，失步则 1 字节重同步）。"""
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
    """收完一轮：每 per_wait 检查一次，连续 quiet_wait 无数据则结束。"""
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


def replay(requests, port, per_wait=0.25, quiet_wait=1.5, progress=False):
    """把请求序列回放给指定端口的服务端，返回 [每轮响应帧列表]。"""
    result = []
    sock = socket.create_connection(("127.0.0.1", port), timeout=5)
    sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    try:
        for idx, req in enumerate(requests):
            try:
                sock.sendall(req)
            except OSError as ex:
                result.append([("SENDFAIL", str(ex).encode())])
                break
            got = recv_frames(sock, per_wait, quiet_wait)
            result.append(got)
            if progress and idx % 20 == 0:
                print("    ... %d/%d" % (idx + 1, len(requests)), flush=True)
    finally:
        try:
            sock.close()
        except OSError:
            pass
    return result


def sig(fr):
    if len(fr) < 10:
        return "SHORT(%d)" % len(fr)
    return "0x%02X/0x%02X len=%d" % (fr[8], fr[6], len(fr))


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    log_path = sys.argv[1]
    argv = sys.argv[2:]

    def opt(name, default):
        if name in argv:
            return argv[argv.index(name) + 1]
        return default

    port_orig = int(opt("--port-orig", "55962"))
    port_rw = int(opt("--port-rw", "55961"))
    per_wait = float(opt("--per-reply-wait", "0.25"))
    quiet_wait = float(opt("--quiet-wait", "1.5"))
    out_path = opt("--out", os.path.join(os.path.dirname(os.path.abspath(__file__)), "replay_diff_report.txt"))

    entries = parse_proxy_log(log_path)
    requests = [b for (t, b) in entries if t == "GS"]
    print("日志 %s：共 %d 帧，其中 GS 请求 %d 条" % (log_path, len(entries), len(requests)))
    if not requests:
        print("没有 GS 请求，退出")
        return 1

    req_sigs = Counter(sig(r) for r in requests)
    print("\n=== 回放的请求签名分布（前 20）===")
    for k, v in req_sigs.most_common(20):
        print("  %-26s x%d" % (k, v))

    print("\n[1/2] 回放给【原版 DS】:%d ..." % port_orig, flush=True)
    t0 = time.time()
    r_orig = replay(requests, port_orig, per_wait, quiet_wait, progress=True)
    print("      完成，用时 %.1fs" % (time.time() - t0))

    print("[2/2] 回放给【重写版 DS】:%d ..." % port_rw, flush=True)
    t0 = time.time()
    r_rw = replay(requests, port_rw, per_wait, quiet_wait, progress=True)
    print("      完成，用时 %.1fs" % (time.time() - t0))

    # ---- 逐请求比对 ----
    # ⚠ 不能用位置对比：两个 DS 的异步推送顺序不同（实测 0x08 那轮原版 37 条 vs 重写 35 条，
    #   且逐条错位），位置比对会产生大量假差异。改用【集合对比】：
    #   比较该轮响应的 (head, sub, len) 多重集合，以及同签名帧的内容集合。
    lines = []
    lines.append("DataServer 离线回放对拍报告")
    lines.append("日志: %s" % log_path)
    lines.append("请求数: %d   原版端口: %d   重写版端口: %d" % (len(requests), port_orig, port_rw))
    lines.append("比对方式: 集合对比（(head,sub,len) 多重集 + 同签名帧内容集）")
    lines.append("")
    same = diff = 0
    diff_list = []
    for i in range(len(requests)):
        a = r_orig[i] if i < len(r_orig) else []
        b = r_rw[i] if i < len(r_rw) else []
        ca = Counter(sig(x) for x in a)
        cb = Counter(sig(x) for x in b)
        detail = []
        for k in sorted(set(ca) | set(cb)):
            if ca.get(k, 0) != cb.get(k, 0):
                detail.append("签名 %-24s 原版 x%-3d 重写 x%d" % (k, ca.get(k, 0), cb.get(k, 0)))
        # 同签名帧的内容比对（只在数量相同时做，避免噪声）
        for k in sorted(set(ca) & set(cb)):
            if ca[k] != cb[k]:
                continue
            fa = [x for x in a if sig(x) == k]
            fb = [x for x in b if sig(x) == k]
            for j in range(len(fa)):
                x, y = fa[j], fb[j]
                if x == y:
                    continue
                d = [q for q in range(min(len(x), len(y))) if x[q] != y[q]]
                detail.append("内容差异 %-24s 偏移 %s" % (k, d[:14]))
                break
        if detail:
            diff += 1
            diff_list.append((i, requests[i], a, b, detail))
        else:
            same += 1

    lines.append("完全一致: %d / %d    有差异: %d" % (same, len(requests), diff))
    lines.append("")
    if diff_list:
        lines.append("=== 差异明细 ===")
        for (i, req, a, b, detail) in diff_list:
            lines.append("--- 请求 #%d  %s" % (i, sig(req)))
            lines.append("    请求 hex: %s" % req[:64].hex())
            lines.append("    原版响应数=%d  重写响应数=%d" % (len(a), len(b)))
            for d in detail[:16]:
                lines.append("      %s" % d)
            lines.append("")
    else:
        lines.append("✅ 所有请求的响应完全一致")

    text = "\n".join(lines)
    io.open(out_path, "w", encoding="utf-8").write(text)
    print("\n" + "=" * 60)
    print(text[:3000])
    print("=" * 60)
    print("\n报告已写入: %s" % out_path)
    return 0


if __name__ == "__main__":
    sys.exit(main())
