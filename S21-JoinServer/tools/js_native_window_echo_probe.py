#!/usr/bin/env python3
"""Do heads 0x01 / 0x02 / 0x03 / 0x04 / 0x40 echo the request window VERBATIM?

    python S21-JoinServer/tools/js_native_window_echo_probe.py

Run the isolated native (build/js_native_ab, port 55975) and this repository's
rewrite (build/js_rewrite_ab/JoinServerAb.ini, port 55985) against the same
scratch database, then read the three verdicts side by side. The native fills
its answers from raw request bytes -- head 0x02 at C:8125-8131, as a 7-byte and
a 4-byte copy executed before the [0x30] gate -- so only a handler that
normalises the account in place can change the case, and nothing in those
copies touches the bytes after the NUL.

Measured 2026-11-05, request window written as 'JsAbOt' + NUL + AA BB CC DD:
  0x01 -> jsabot + zero tail   (the login handler memsets the window to 11
                               bytes at C:7619-7621, so the tail really is gone)
  0x02 -> JsAbOt + AA BB CC DD (verbatim, sender's case intact)
  0x03 -> JsAbOt + AA BB CC DD (verbatim: this handler normalises nothing)
  0x04 -> jsabot + AA BB CC DD at [6..16], and JsAbOt + AA BB CC DD at
           [17..27] -- two windows, two provenances: the first comes from the
           in-place-normalised account, the second from request +0x11, which
           nothing ever touches
  0x40 -> jsabot + AA BB CC DD (account lowered in place, tail intact)
That is what JoinProtocol.WriteAccountWindow encodes (台账 C-18/C-23); before
the fix the rewrite rendered every one of them through
WriteFixedString(NormalizeAccount(...)) and lost both the case and the tail.

Every request below takes a read-only branch, so nothing lands in the database:
  0x01 wrong password      -- answer 0, no MEMB_STAT write
  0x02 [0x30]=1            -- short-circuit: no record lookup, no SQL, no delete
  0x03 no record           -- refused [43]=0 before any write
  0x04 bogus stamp         -- refused [42]=4 before any write
  0x40 (no MEMB_STAT row)  -- refused 25, echo region still present
Point it at a scratch database only, never the delivery MuOnline.
"""
import os
import socket
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import js_native_login_echo_probe as P
from js_native_duplicate_login_probe import _restore_frame

ACCOUNT = "jsabot"    # exists in the scratch DB, so the handlers answer at all
TAIL = bytes([0xAA, 0xBB, 0xCC, 0xDD])
WINDOW = b"JsAbOt" + bytes([0]) + TAIL   # 11 bytes: mixed case, then bytes after the NUL


def with_window(frame: bytes) -> bytes:
    buf = bytearray(frame)
    buf[6:6 + len(WINDOW)] = WINDOW
    return bytes(buf)


def frame_connect_short(source: int, target: int) -> bytes:
    buf = bytearray(0x3A)
    buf[0], buf[1], buf[2] = 0xC1, 0x3A, 0x03
    buf[4:6] = (7).to_bytes(2, "little")
    buf[6:6 + len(WINDOW)] = WINDOW
    buf[24:32] = (0x1122334455667788).to_bytes(8, "little")
    buf[32:43] = bytes(0x30 + i for i in range(11))
    buf[44:46] = source.to_bytes(2, "little")
    buf[46:48] = target.to_bytes(2, "little")
    return bytes(buf)


def frame_connect(stamp: bytes) -> bytes:
    buf = bytearray(0x30)
    buf[0], buf[1], buf[2] = 0xC1, 0x30, 0x04
    buf[4:6] = (7).to_bytes(2, "little")
    buf[6:6 + len(WINDOW)] = WINDOW
    buf[0x11:0x11 + len(WINDOW)] = WINDOW
    buf[0x20:0x30] = stamp
    return bytes(buf)


def open_gs(port: int) -> socket.socket:
    sock = socket.create_connection(("127.0.0.1", port), timeout=8)
    sock.sendall(P.build_registration("ABGS", 20, port, 1))
    time.sleep(0.35)
    sock.settimeout(0.4)
    try:
        while True:
            sock.recv(65536)
    except (TimeoutError, OSError):
        pass
    return sock


def ask(sock: socket.socket, frame: bytes) -> bytes:
    sock.sendall(frame)
    time.sleep(0.8)
    sock.settimeout(3)
    try:
        return sock.recv(4096)
    except (TimeoutError, OSError):
        return b""


CASES = [
    ("0x01 login", with_window(P.build_login(ACCOUNT, "wrongpw", 20))),
    ("0x02 flag=1", with_window(P.build_disconnect(7, ACCOUNT, 1, 0x1122334455667788))),
    ("0x03 move", frame_connect_short(20, 21)),
    ("0x04 reconnect", frame_connect(bytes(range(16)))),
    ("0x40 restore", with_window(bytes(_restore_frame(ACCOUNT, 7, 20)))),
]

for port, label in ((55975, "native"), (55985, "rewrite")):
    print("\n##### " + label + " :" + str(port))
    try:
        sock = open_gs(port)
    except OSError as error:
        print("  connect failed: " + str(error))
        continue
    for name, frame in CASES:
        reply = ask(sock, frame)
        echo = reply[6:17] if len(reply) > 16 else b""
        if not reply:
            verdict = "no reply"
        elif echo == WINDOW:
            verdict = "VERBATIM"
        elif echo[:6] == b"jsabot" and echo[7:] == TAIL:
            verdict = "LOWERED + tail kept"
        elif echo[:6] == b"jsabot":
            verdict = "LOWERED + tail dropped"
        else:
            verdict = "OTHER"
        print("  " + name + " reply=" + str(len(reply)) + "B echo=" + repr(echo) + " => " + verdict)
        if reply:
            print("      full=" + reply.hex(" "))
    sock.close()
    time.sleep(0.3)
