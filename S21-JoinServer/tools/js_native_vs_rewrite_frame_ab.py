#!/usr/bin/env python3
"""A/B one request between the native JoinServer and this repository's rewrite.

Both servers are pointed at the SAME scratch database, get the SAME registration
and the SAME head-0x01 request, and the answers are compared over the window the
native demonstrably writes (see S21-JoinServer/docs/JoinServer_协议与取证手册.md
"登录应答"). The native leaves stale stack in [17..23] and [74..79] and answers
[3]=06; the rewrite zeroes those and keeps [3] clear, so they are excluded and
recorded as registered divergences rather than diffs.

Harness used to establish the 2026-11-05 field set:
    native : S21/_s21_re/.../JoinServer.exe  --port 55975 (scratch DB, ini must
             carry NewLicenseServer=1 or every 0x01 answers 4)
    rewrite: JoinServer.Rewrite.exe --config build/js_rewrite_ab/JoinServerAb.ini
             (--port 55985)

The success branch WRITES MEMB_STAT on both sides, so run this only against a
scratch DB (MuJsAB_*), never against the delivery MuOnline.

Usage:
    python S21-JoinServer/tools/js_native_vs_rewrite_frame_ab.py
    python S21-JoinServer/tools/js_native_vs_rewrite_frame_ab.py --account jsabot \
        --password amon --native-port 55975 --rewrite-port 55985
"""
from __future__ import annotations

import argparse
import os
import socket
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import js_native_login_echo_probe as probe  # frame builders live here

# [4..16] header echo + account, [24..45] AccountIndex/credential, [46..73] result
# code through the expiry text. Windows the native does not write are excluded.
WRITTEN = ((4, 17), (24, 46), (46, 74))


def ask(port: int, name: str, code: int, account: str, password: str,
        hwid: bytes | None = None) -> bytes:
    """Register as a GameServer, send one head-0x01, return the answer frame."""
    with socket.create_connection(("127.0.0.1", port), timeout=8) as sock:
        sock.sendall(probe.build_registration(name, code, port, 1))
        time.sleep(0.25)
        drain(sock)
        request = (probe.build_login(account, password, code)
                   if hwid is None else probe.build_login(account, password, code, hwid))
        sock.sendall(request)
        time.sleep(0.45)
        return sock.recv(4096)


def drain(sock: socket.socket) -> None:
    """Read whatever is already buffered (registration ack / service replay)."""
    sock.settimeout(0.4)
    while True:
        try:
            chunk = sock.recv(65536)
        except (TimeoutError, OSError):
            return
        if not chunk:
            return


def written_window(frame: bytes) -> bytes:
    out = bytearray()
    for start, end in WRITTEN:
        out += frame[start:end]
    return bytes(out)


def diff_positions(left: bytes, right: bytes) -> list[int]:
    """Frame indexes where the two written windows disagree."""
    offsets = [index for start, end in WRITTEN for index in range(start, end)]
    return [offset for index, offset in enumerate(offsets)
            if index < len(left) and index < len(right) and left[index] != right[index]]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--native-port", type=int, default=55975)
    parser.add_argument("--rewrite-port", type=int, default=55985)
    parser.add_argument("--account", default="jsabot")
    parser.add_argument("--password", default="amon",
                        help="must match the scratch DB row to reach [46]=1")
    parser.add_argument("--server-code", type=int, default=20)
    parser.add_argument("--server-name", default="ABGS")
    parser.add_argument("--absent-account", default="jszzabsent")
    arguments = parser.parse_args()

    cases = [
        ("absent account -> 2", arguments.absent_account, "whatever"),
        ("wrong password -> 0", arguments.account, "definitely-wrong-on-purpose"),
        ("correct password -> 1", arguments.account, arguments.password),
    ]

    failures = 0
    for label, account, password in cases:
        native = ask(arguments.native_port, arguments.server_name,
                     arguments.server_code, account, password)
        ours = ask(arguments.rewrite_port, arguments.server_name,
                   arguments.server_code, account, password)
        native_window, our_window = written_window(native), written_window(ours)
        positions = diff_positions(native_window, our_window)
        verdict = "MATCH" if not positions else "DIFF"
        if positions:
            failures += 1
        print(f"[{verdict}] {label}: native[46]={native[46]:d} ours[46]={ours[46]:d}")
        if positions:
            print("        differing frame indexes:",
                  ", ".join(f"[{p}]=0x{native[p]:02x} vs 0x{ours[p]:02x}" for p in positions))
        print("        native:", native_window.hex())
        print("        ours  :", our_window.hex())

    print("written-window diffs:", failures)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
