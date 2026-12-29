#!/usr/bin/env python3
"""Drive one JoinServer head sequence and print every reply, for native-vs-rewrite A/B.

Companion to js_native_login_echo_probe.py. That one stays read-only; this one is the
write-side sequence (login-success, restore, level, query, disconnect, service info),
so it must only ever point at a JoinServer whose `JoinServerODBC` names a scratch
database — the isolated copy under build/js_native_ab, never the delivery MuOnline.

    python S21-JoinServer/tools/js_head_sequence_probe.py --port 55975 --account jsabot
"""
from __future__ import annotations

import argparse
import socket
import struct
import sys

ACCOUNT_BYTES = 11
HWID = b"01234567-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"


def text(value: bytes) -> str:
    return repr(value.split(b"\x00")[0].decode("latin1", "replace"))


def frame(sub: int, body: bytes, head: int = 0xC1) -> bytes:
    total = 3 + len(body)
    return bytes([head, total, sub]) + body


def pad(value: str, size: int) -> bytes:
    raw = value.encode("ascii", "ignore")[: size - 1]
    return raw + b"\x00" * (size - len(raw))


def build_registration(server_code: int, name: str, port: int) -> bytes:
    """Wire: C1 3A 00 [3]=id [4..5]=port [6..0x37]=name(50B) [0x38..0x39]=server code."""
    body = bytearray(0x37)
    body[0] = 0x01                                   # declared id  -> wire [3]
    struct.pack_into("<H", body, 1, port)            # wire [4..5]
    body[3:3 + 0x32] = pad(name, 0x32)              # wire [6..0x37]
    struct.pack_into("<H", body, 0x35, server_code)  # wire [0x38..0x39]
    return frame(0x00, bytes(body))


def build_login(account: str, password: str, user_index: int, hwid: bytes = HWID) -> bytes:
    body = bytearray(0x75)
    struct.pack_into("<H", body, 1, user_index)          # [4..5]
    body[3:3 + ACCOUNT_BYTES] = pad(account, ACCOUNT_BYTES)
    body[0x0E:0x0E + 0x1B] = pad(password, 0x1B)        # [17..43]
    body[0x1C:0x1C + 16] = bytes(range(16))              # session blob
    body[0x29:0x29 + len(hwid)] = hwid                  # [44..117]
    return frame(0x01, bytes(body))


def build_restore(account: str, user_index: int, server_code: int = 0) -> bytes:  # noqa: C901
    """Wire for 0x40 is 18B; the native handler reads only +4, +6 and +0xD.
    +0xD is the two bytes after the 11-byte account, so it is the target server code."""
    body = bytearray(0x0F)
    struct.pack_into("<H", body, 1, user_index)          # wire [4..5]
    body[3:3 + ACCOUNT_BYTES] = pad(account, ACCOUNT_BYTES)  # wire [6..16]
    struct.pack_into("<H", body, 10, server_code)        # wire [0x10]?? see note
    return frame(0x40, bytes(body))


def build_account_query(account: str, user_index: int, stamp: int) -> bytes:
    body = bytearray(0x1D)
    struct.pack_into("<H", body, 1, user_index)
    body[3:3 + ACCOUNT_BYTES] = pad(account, ACCOUNT_BYTES)
    struct.pack_into("<Q", body, 0x15, stamp)
    return frame(0x05, bytes(body))


def build_set_level(account: str, level: int, expire: int) -> bytes:
    body = bytearray(0x15)
    body[3:3 + ACCOUNT_BYTES] = pad(account, ACCOUNT_BYTES)
    struct.pack_into("<H", body, 0x0F, level)
    struct.pack_into("<I", body, 0x11, expire)
    return frame(0x11, bytes(body))


def build_disconnect(account: str, user_index: int, flag: int, stamp: int) -> bytes:
    body = bytearray(0x2E)
    struct.pack_into("<H", body, 1, user_index)
    body[3:3 + ACCOUNT_BYTES] = pad(account, ACCOUNT_BYTES)
    struct.pack_into("<Q", body, 0x15, stamp)
    body[0x2D] = flag
    return frame(0x02, bytes(body))


def build_service_info(ip: str, blob: bytes) -> bytes:
    body = bytearray(0x5A)
    body[0:0x10] = pad(ip, 0x10)
    body[0x10:0x10 + min(len(blob), 74)] = blob[:74]
    return frame(0x50, bytes(body))


def replies(sock: socket.socket, limit: int = 8) -> list[bytes]:
    out: list[bytes] = []
    sock.settimeout(2.0)
    for _ in range(limit):
        try:
            header = sock.recv(3)
        except (TimeoutError, socket.timeout):
            break
        if len(header) < 3:
            break
        declared = header[1]
        body = b""
        while len(body) < max(0, declared - 3):
            try:
                chunk = sock.recv(declared - 3 - len(body))
            except (TimeoutError, socket.timeout):
                break
            if not chunk:
                break
            body += chunk
        out.append(header + body)
        if len(header + body) < declared:
            break
    return out


def report(label: str, frames: list[bytes]) -> None:
    if not frames:
        print("  %-22s <no reply>" % label)
        return
    for reply in frames:
        note = ""
        if len(reply) > 46 and reply[2] == 0x01:
            note = " result[46]=%d account[6..17]=%s" % (reply[46], text(reply[6:17]))
        elif len(reply) > 32 and reply[2] == 0x02:
            note = " result[32]=%d account[6..17]=%s stamp[24..32]=%s" % (
                reply[32], text(reply[6:17]), reply[24:32].hex(" "))
        elif len(reply) > 34 and reply[2] == 0x05:
            note = " level[32..34]=%d expire[34..54]=%s account=%s" % (
                struct.unpack_from("<H", reply, 32)[0], text(reply[34:54]), text(reply[6:17]))
        print("  %-22s %s%s" % (label, reply.hex(" "), note))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=55975)
    parser.add_argument("--account", default="jsabot")
    parser.add_argument("--password", default="amon")
    parser.add_argument("--server-code", type=int, default=20)
    parser.add_argument("--server-name", default="ABGS")
    parser.add_argument("--stamp", default="0011223344556677")
    parser.add_argument("--hwid", default="",
                        help="override the reported HWID (capacity gate keys on it)")
    parser.add_argument("--share-connection", action="store_true",
                        help="send the whole sequence on one socket (default: a fresh "
                             "connection per head — the 0x01 and 0x40 responses share the "
                             "header C1 50 01, so a reply that arrives late is otherwise "
                             "attributed to the wrong request)")
    arguments = parser.parse_args()
    stamp = int(arguments.stamp, 16)

    cases = [
        ("0x01 login(ok pwd)", build_login(arguments.account, arguments.password, 0x1234,
                                       arguments.hwid.encode() if arguments.hwid else HWID)),
        ("0x40 restore", build_restore(arguments.account, 0x1234, arguments.server_code)),
        ("0x05 query", build_account_query(arguments.account, 0x1234, stamp)),
        ("0x50 service info", build_service_info("127.0.0.1", bytes(range(0x40, 0x40 + 74)))),
        ("0x11 set level", build_set_level(arguments.account, 7, 1_700_000_000)),
        ("0x02 disconnect", build_disconnect(arguments.account, 0x1234, 0, stamp)),
    ]
    print("target %s:%d  account=%r  serverCode=%d  per-connection=%s"
          % (arguments.host, arguments.port, arguments.account, arguments.server_code,
             "off" if arguments.share_connection else "on"))

    shared: socket.socket | None = None
    if arguments.share_connection:
        shared = socket.create_connection((arguments.host, arguments.port), timeout=6)

    for label, payload in cases:
        own = shared is None
        sock = socket.create_connection((arguments.host, arguments.port), timeout=6) if own else shared
        try:
            sock.sendall(build_registration(arguments.server_code, arguments.server_name, arguments.port))
            opening = replies(sock)
            if label.startswith("0x00"):
                report(label, opening)
            sock.sendall(payload)
            report(label, replies(sock))
        finally:
            if own:
                sock.close()
    if shared is not None:
        shared.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
