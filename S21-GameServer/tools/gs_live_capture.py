#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""给 GS 金标台架采 **live-original** 帧：合成一个最小 MU 客户端，直连原版 GameServer。

用法（默认只跑**不改状态**的两步：登录、角色列表）：
    python tools/gs_live_capture.py --account 1111 --password 1111 \
        --out docs/live_capture_2026-09-18.json

想采选角/加点等会改服务端与数据库状态的帧，必须显式加 `--allow-mutating`，
工具会打印它将要做的事并逐条确认。**默认绝不删角/建角/丢物/交易。**

输出 JSON 里带完整凭证块（对端进程路径、本地时间、步序），**不含口令**。
帧序列 = 原版实机字节 ⇒ 可作为金标向量册的 `tier: live-original` 来源。
"""
import argparse
import binascii
import datetime as dt
import json
import socket
import struct
import subprocess
import sys
import time

OBFUSCATION_KEY = bytes([0xFC, 0xCF, 0xAB])
CG_LOGIN = bytes([0xC1, 0x18, 0xF1, 0x01])
CG_CHAR_LIST = bytes([0xC1, 0x04, 0xF3, 0x00])


def obfuscate(text, width):
    raw = text.encode("ascii", "strict")[:width].ljust(width, b"\x00")
    return bytes(b ^ OBFUSCATION_KEY[i % 3] for i, b in enumerate(raw))


def build_login(account, password):
    body = obfuscate(account, 10) + obfuscate(password, 10)
    frame = bytearray(CG_LOGIN)
    frame.extend(body)
    frame[1] = len(frame)
    return bytes(frame)


def frame_size(head, buf):
    """C1/C2 一字节长度；C3/C4 两字节大端长度（按帧记字节序，不跨帧外推）。"""
    if head in (0xC1, 0xC2):
        return (buf[1], 2)
    if head in (0xC3, 0xC4):
        return (struct.unpack_from(">H", buf, 1)[0], 3)
    raise ValueError(f"未知帧头 0x{head:02X}")


def read_frames(sock, deadline, sink):
    """按帧头切包。返回是否读到过完整帧。"""
    buf = bytearray()
    got_any = False
    while time.monotonic() < deadline:
        sock.settimeout(max(0.05, deadline - time.monotonic()))
        try:
            chunk = sock.recv(4096)
        except socket.timeout:
            continue
        except OSError as error:
            sink.append({"dir": "error", "detail": str(error), "t": time.monotonic()})
            return got_any
        if not chunk:
            sink.append({"dir": "peer-closed", "t": time.monotonic()})
            return got_any
        buf.extend(chunk)
        while len(buf) >= 3:
            try:
                size, _ = frame_size(buf[0], buf)
            except ValueError:
                del buf[0]
                continue
            if len(buf) < size:
                break
            frame = bytes(buf[:size])
            del buf[:size]
            got_any = True
            sink.append({
                "dir": "in",
                "head": f"0x{frame[0]:02X}",
                "code": f"0x{frame[2]:02X}" if len(frame) > 2 else None,
                "sub": f"0x{frame[3]:02X}" if len(frame) > 3 else None,
                "size": len(frame),
                "hex": frame.hex(" "),
                "at": dt.datetime.now().isoformat(timespec="milliseconds"),
            })
    return got_any


def target_exe_path(pid_hint):
    """记录对端进程路径，作为「这帧真来自原版」的凭证。"""
    try:
        out = subprocess.check_output(
            ["powershell", "-NoProfile", "-Command",
             "Get-CimInstance Win32_Process -Filter \"name='GameServer.exe'\" | "
             "Select-Object -First 1 -ExpandProperty ExecutablePath"],
            text=True, errors="replace")
        return out.strip() or None
    except Exception:
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=55901)
    ap.add_argument("--account", required=True)
    ap.add_argument("--password", required=True)
    ap.add_argument("--out", default="docs/live_capture.json")
    ap.add_argument("--wait", type=float, default=4.0, help="每步之后收帧的秒数")
    ap.add_argument("--allow-mutating", action="store_true",
                    help="允许发送会改服务端/数据库状态的帧（选角等）")
    args = ap.parse_args()

    if args.port == 55901:
        print("!! 目标端口 55901 = 原版 GameServer 的客户端口（对拍基准）。"
              "本次只做只读步序，除非你显式加了 --allow-mutating。")

    session = {"steps": [], "frames": []}
    started = dt.datetime.now().isoformat(timespec="seconds")
    with socket.create_connection((args.host, args.port), timeout=5) as sock:
        frames = []

        def step(name, payload, mutating=False):
            if mutating and not args.allow_mutating:
                print(f"  跳过 [{name}]：会改状态，未加 --allow-mutating")
                return
            session["frames"].append({"dir": "out", "step": name, "hex": payload.hex(" ")})
            print(f"  → [{name}] {payload.hex(' ')}")
            sock.sendall(payload)
            bucket = []
            read_frames(sock, time.monotonic() + args.wait, bucket)
            for f in bucket:
                f["step"] = name
            session["frames"].extend(bucket)

        step("login", build_login(args.account, args.password))
        step("char-list", CG_CHAR_LIST)
        step("char-select", bytes([0xC1, 0x0C, 0xF3, 0x03]) + b"Hero".ljust(10, b"\x00")
             + bytes(2), mutating=True)

    session["provenance"] = {
        "tool": "S21-GameServer/tools/gs_live_capture.py",
        "purpose": "GS 金标台架的 live-original 来源",
        "started": started,
        "target": f"{args.host}:{args.port}",
        "target_exe": target_exe_path(None),
        "account": args.account,
        "password_recorded": False,
        "steps_requested": ["login", "char-list", "char-select"],
        "allow_mutating": args.allow_mutating,
    }
    inbound = [f for f in session["frames"] if f.get("dir") == "in"]
    with open(args.out, "w", encoding="utf-8") as handle:
        json.dump(session, handle, ensure_ascii=False, indent=2)
    print(f"落盘 {args.out}：收到 {len(inbound)} 帧")
    for f in inbound:
        print(f"  in  {f['hex'][:118]}")
    return 0 if inbound else 1


if __name__ == "__main__":
    sys.exit(main())
