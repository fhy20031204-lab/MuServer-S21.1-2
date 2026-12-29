#!/usr/bin/env python3
"""Reproduce the duplicate-login judgment split between the native and the rewrite.

Sequence (all on one DB, three fresh TCP connections):
  1. GS A registers (head 0x00) and sends 0x01 with a matching password  -> 1
  2. GS B registers with a different server code and sends 0x01 for the SAME
     account                                                            -> native 3, rewrite 1
  3. GS A's socket is watched for the C1 20 30 kick frame the native pushes
  4. GS C registers and sends 0x40 (restore) for that account           -> native 25, rewrite 1

Steps 2 and 4 are the D-42 gap (JS-D.json): the native's "already online"
decision reads the state table that its own 0x01 success wrote, while this
repository decides from the in-memory session record that only 0x40 creates.

The success branch WRITES MEMB_STAT, so aim this only at a scratch database.
Harness as used on 2026-11-05:
    native : JoinServer.exe in build/js_native_ab/ (ini must carry
             NewLicenseServer=1, else every 0x01 answers 4) on 55975
    rewrite: JoinServer.Rewrite.exe --config build/js_rewrite_ab/JoinServerAb.ini on 55985

Usage:
    python S21-JoinServer/tools/js_native_duplicate_login_probe.py --port 55975 --label native
    python S21-JoinServer/tools/js_native_duplicate_login_probe.py --port 55985 --label rewrite
"""
from __future__ import annotations

import argparse
import os
import socket
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import js_native_login_echo_probe as login_probe

KICK_HEAD = (0xC1, 0x20, 0x30)


def open_game_server(port: int, name: str, code: int, declared_id: int) -> socket.socket:
    sock = socket.create_connection(("127.0.0.1", port), timeout=8)
    sock.sendall(login_probe.build_registration(name, code, port, declared_id))
    time.sleep(0.3)
    drain(sock)
    return sock


def drain(sock: socket.socket) -> None:
    sock.settimeout(0.4)
    while True:
        try:
            chunk = sock.recv(65536)
        except (TimeoutError, OSError):
            return
        if not chunk:
            return


def login(sock: socket.socket, account: str, password: str, code: int) -> bytes:
    sock.sendall(login_probe.build_login(account, password, code))
    time.sleep(0.45)
    return sock.recv(4096)


def result_code(frame: bytes) -> int | None:
    return frame[46] if len(frame) > 46 else None


def find_kick(frame: bytes) -> bytes | None:
    """The kick may share a TCP segment with the answer, so scan the buffer."""
    for index in range(0, max(0, len(frame) - 2)):
        if tuple(frame[index:index + 3]) == KICK_HEAD:
            size = frame[index + 1]
            return frame[index:index + size] if size else frame[index:]
    return None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=55975)
    parser.add_argument("--label", default="target")
    parser.add_argument("--account", default="jsabot")
    parser.add_argument("--password", default="amon")
    parser.add_argument("--restore-user-index", type=int, default=1)
    parser.add_argument("--keep-state", action="store_true",
                        help="skip the final MEMB_STAT-cleanup warning")
    arguments = parser.parse_args()

    first = open_game_server(arguments.port, "ABGS", 20, 1)
    answer_one = login(first, arguments.account, arguments.password, 20)
    print(f"{arguments.label}: 0x01 (GS A)            -> [46]={result_code(answer_one)}")

    second = open_game_server(arguments.port, "ABGS2", 21, 2)
    answer_two = login(second, arguments.account, arguments.password, 21)
    kick = find_kick(answer_two)
    if kick is None:
        time.sleep(0.5)
        first.settimeout(1.0)
        try:
            kick = find_kick(first.recv(4096))
        except (TimeoutError, OSError):
            kick = None
    print(f"{arguments.label}: 0x01 (GS B, same acct) -> [46]={result_code(answer_two)} "
          f"kick={'C1 20 30 len ' + str(len(kick)) if kick else 'none'}")

    third = open_game_server(arguments.port, "ABGS3", 22, 3)
    third.sendall(bytes(_restore_frame(arguments.account, arguments.restore_user_index, 22)))
    time.sleep(0.5)
    restore = third.recv(4096)
    print(f"{arguments.label}: 0x40 after 0x01        -> [46]={result_code(restore)}")

    for sock in (first, second, third):
        sock.close()
    if not arguments.keep_state:
        print(f"{arguments.label}: note - MEMB_STAT now carries a row for {arguments.account!r}; "
              "clear it before the next run if the fixture matters")
    return 0


def _restore_frame(account: str, user_index: int, server_code: int) -> list[int]:
    """C1 12 40: [4..5] UserIndex, [6..16] account (native 18B request)."""
    frame = bytearray(0x12)
    frame[0], frame[1], frame[2] = 0xC1, 0x12, 0x40
    frame[4] = user_index & 0xFF
    frame[5] = (user_index >> 8) & 0xFF
    raw = account.encode("ascii", "ignore")[:10]
    frame[6:6 + len(raw)] = raw
    frame[17] = server_code & 0xFF
    return list(frame)


if __name__ == "__main__":
    sys.exit(main())
