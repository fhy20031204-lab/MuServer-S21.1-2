#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""连接 GS 游戏端口，记录服务器推来的每一帧（客户端链路真值采集）。

只连不登录：适合看「服务端 accept 后会主动推什么」，不产生账号/存档副作用。
用法（在仓库根执行）:
    python "Test Bot/probe_client.py" --port 55901 --seconds 12
    python "Test Bot/probe_client.py" --port 55901 --send "C10E..."     # 连接后先发一条入站帧
"""
import argparse, socket, time, sys

HEADS = {0xC1: 'C1', 0xC2: 'C2', 0xC3: 'C3', 0xC4: 'C4'}

def now():
    return time.strftime('%H:%M:%S') + f'.{int(time.time()*1000)%1000:03d}'

def split_frames(buf: bytes):
    """按 MU 头切帧；返回 (frames, rest)"""
    out = []
    i = 0
    while i < len(buf):
        t = buf[i]
        if t == 0xC1:
            if i + 2 > len(buf): break
            ln = buf[i+1]
            if ln < 3: break
            if i + ln > len(buf): break
            out.append(buf[i:i+ln]); i += ln
        elif t in (0xC2, 0xC4):
            if i + 3 > len(buf): break
            ln = (buf[i+1] << 8) | buf[i+2]
            if ln < 4: break
            if i + ln > len(buf): break
            out.append(buf[i:i+ln]); i += ln
        elif t == 0xC3:
            if i + 2 > len(buf): break
            ln = buf[i+1]
            if ln < 3: break
            if i + ln > len(buf): break
            out.append(buf[i:i+ln]); i += ln
        else:
            # 不是已知头，丢弃一个字节继续找
            i += 1
    return out, buf[i:]

def describe(f: bytes):
    t = f[0]
    if t == 0xC1:
        return f"C1 len={f[1]:<3} head={f[2]:02X} sub={f[3]:02X}"
    if t in (0xC2, 0xC4):
        ln = (f[1] << 8) | f[2]
        return f"{HEADS[t]} len={ln:<4} head={f[3]:02X} sub={f[4]:02X}"
    if t == 0xC3:
        return f"C3 len={f[1]}"
    return f"?{t:02X}"

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--host', default='127.0.0.1')
    ap.add_argument('--port', type=int, default=55901)
    ap.add_argument('--seconds', type=float, default=12)
    ap.add_argument('--send', default='')
    ap.add_argument('--label', default='client')
    a = ap.parse_args()

    s = socket.create_connection((a.host, a.port), timeout=5)
    s.settimeout(0.5)
    print(f"{now()} [{a.label}] connected {a.host}:{a.port}", flush=True)
    if a.send:
        payload = bytes.fromhex(a.send.replace(' ', ''))
        s.sendall(payload)
        print(f"{now()} [{a.label}] TX {len(payload)}B  {payload.hex(' ')}", flush=True)

    buf = b''
    end = time.time() + a.seconds
    total = 0
    while time.time() < end:
        try:
            chunk = s.recv(65536)
        except socket.timeout:
            continue
        except ConnectionResetError:
            print(f"{now()} [{a.label}] peer RESET (10054)", flush=True)
            break
        if not chunk:
            print(f"{now()} [{a.label}] peer closed", flush=True)
            break
        buf += chunk
        frames, buf = split_frames(buf)
        for f in frames:
            total += 1
            print(f"{now()} [{a.label}] RX {len(f):<4}B {describe(f):<34} {f.hex(' ')}", flush=True)
    s.close()
    print(f"{now()} [{a.label}] total {total} frame(s), {len(buf)} byte(s) residual: {buf.hex(' ')}", flush=True)

if __name__ == '__main__':
    main()
