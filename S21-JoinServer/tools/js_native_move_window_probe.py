#!/usr/bin/env python3
"""Drive heads 0x03 / 0x04 / 0x02(flag=0) into their SUCCESS branches with a
hostile account window and compare native vs rewrite byte for byte.

    python S21-JoinServer/tools/js_native_move_window_probe.py

The 2026-11-05 window-echo round only reached the read-only branches of
0x03/0x04 (refused 0 / refused 4), because entering the success branches needs
a record plus a real 16B switch ticket -- open item ③ in JoinServer_总览 §三.
This probe reaches them symmetrically on BOTH sides:

  0. GS A (code 20) and GS B (code 21) register; both send 0x20 counts so the
     0x03 capacity gate (Cur<Max, 未上报⇒判满) has numbers to read.
  1. 0x01 login jsabot (native creates the session record, rewrite does not --
     the documented D-42 difference) -- this also writes MEMB_STAT on both.
  2. 0x02 flag=0 -- deletes the native record; the rewrite has none and
     answers 0. After this both sides hold: no record, MEMB_STAT row present.
  3. 0x40 restore -- the record-creating leg BOTH sides share (row exists,
     no record yet). Native answers 1, rewrite answers 1.
  4. 0x03 move with window 'JsAbOt'+NUL+AA BB CC DD -- measures (a) whether the
     record lookup normalises the hostile window, (b) the success response's
     account window and 16B ticket at [52..68).
  5. 0x04 reconnect carrying that ticket at [32..48) -- measures both response
     windows ([6..16] vs [17..27]) in the success branch.
  6. 0x02 flag=0 with the hostile window while the record exists -- the
     verbatim-echo + stamp-echo path (C:8183-8188) plus lookup normalisation.

Scratch database only (MuJsAB_*, jsabot/amon, MD5Encryption=0). The 0x01 and
0x40 success branches write MEMB_STAT; step 6 restores ConnectStat=0. Run
against the isolated native (55975) and the rewrite (55985), never the
delivery 55970.
"""
from __future__ import annotations

import argparse
import socket
import sys
import time

sys.path.insert(0, __file__.rsplit("\\", 1)[0])
import js_native_login_echo_probe as P
from js_native_account_query_probe import split_frames, drain_all
from js_native_duplicate_login_probe import _restore_frame

ACCOUNT = "jsabot"
PASSWORD = "amon"
SESSION_INDEX = 0x1234
TAIL = bytes([0xAA, 0xBB, 0xCC, 0xDD])
WINDOW = b"JsAbOt" + bytes([0]) + TAIL[:4]  # 11 bytes: mixed case, NUL, non-zero tail
ECHO = 0x1122334455667788


def with_window(frame: bytes, offset: int = 6) -> bytes:
    buf = bytearray(frame)
    buf[offset:offset + len(WINDOW)] = WINDOW
    return bytes(buf)


def frame_move(source: int, target: int) -> bytes:
    """head 0x03, 0x3A bytes. Rate-limit index [0x35]=1: the harness ini only
    configures the _0 limiter row (MaxSwitchCount_0=1 / TimeCheck_0=30), row 1
    is all-zero => the 55 branch stays unreachable, so repeated moves are free."""
    buf = bytearray(0x3A)
    buf[0], buf[1], buf[2] = 0xC1, 0x3A, 0x03
    buf[4:6] = SESSION_INDEX.to_bytes(2, "little")
    buf[6:6 + len(WINDOW)] = WINDOW
    buf[24:32] = ECHO.to_bytes(8, "little")
    buf[32:43] = bytes(0x30 + i for i in range(11))
    buf[44:46] = source.to_bytes(2, "little")
    buf[46:48] = target.to_bytes(2, "little")
    buf[0x34] = 1
    buf[0x35] = 1
    return bytes(buf)


def frame_reconnect(stamp16: bytes) -> bytes:
    """head 0x04, 0x30 bytes: hostile window at [6..17) AND [17..28)."""
    buf = bytearray(0x30)
    buf[0], buf[1], buf[2] = 0xC1, 0x30, 0x04
    buf[4:6] = SESSION_INDEX.to_bytes(2, "little")
    buf[6:6 + len(WINDOW)] = WINDOW
    buf[0x11:0x11 + len(WINDOW)] = WINDOW
    buf[0x20:0x30] = stamp16
    return bytes(buf)


def open_gs(port: int, name: str, code: int) -> socket.socket:
    sock = socket.create_connection(("127.0.0.1", port), timeout=8)
    sock.sendall(P.build_registration(name, code, port, 1))
    time.sleep(0.35)
    P.drain(sock)
    return sock


def ask(sock: socket.socket, frame: bytes, label: str, quiet: float = 1.0) -> None:
    sock.sendall(frame)
    for frame in drain_all(sock, quiet):
        print("  " + label + " -> " + describe(frame))


def describe(frame: bytes) -> str:
    sub = frame[2] if len(frame) > 2 else 0
    if sub == 0x01 and len(frame) > 46:
        return ("login 80B: [6..16]=%r [24..32]=%s result[46]=%d"
                % (P.readable(frame[6:17]), frame[24:32].hex(" "), frame[46]))
    if sub == 0x40 and len(frame) > 46:
        return ("restore 80B: [6..16]=%r [24..32]=%s [32..46]=%r result[46]=%d"
                % (P.readable(frame[6:17]), frame[24:32].hex(" "),
                   P.readable(frame[32:46]), frame[46]))
    if sub == 0x03 and len(frame) >= 0x48:
        return ("move 72B: [6..16]=%r [24..32]=%s [43]=%d [44..52]=%s tick[52..68]=%s"
                % (P.readable(frame[6:17]), frame[24:32].hex(" "), frame[43],
                   frame[44:52].hex(" "), frame[52:68].hex(" ")))
    if sub == 0x04 and len(frame) >= 0x58:
        return ("reconnect 88B: [6..16]=%r [17..27]=%r [42]=%d [44..52]=%s [80..87]=%s"
                % (P.readable(frame[6:17]), P.readable(frame[17:28]), frame[42],
                   frame[44:52].hex(" "), frame[80:88].hex(" ")))
    if sub == 0x02 and len(frame) >= 33:
        return ("disconnect 40B: [6..16]=%r [24..32]=%s result[32]=%d"
                % (P.readable(frame[6:17]), frame[24:32].hex(" "), frame[32]))
    if sub == 0x40 or sub == 0x0C:
        return "user-count broadcast %s" % frame[3:].hex(" ")
    return "%dB sub=%02X: %s" % (len(frame), sub, frame.hex(" "))


def run_side(port: int, label: str) -> None:
    print("\n##### " + label + " :" + str(port))
    try:
        owner = open_gs(port, "ABGS1", 20)
        target = open_gs(port, "ABGS2", 21)
    except OSError as error:
        print("  connect failed: " + str(error))
        return
    try:
        # 0. counts so the 0x03 capacity gate sees Cur<Max.
        owner.sendall(P.build_user_count(9, 300))
        target.sendall(P.build_user_count(7, 300))
        time.sleep(0.6)
        drain_all(owner, 0.6)
        drain_all(target, 0.6)

        # 1. login (native: creates the record; rewrite: none -- D-42).
        ask(owner, P.build_login(ACCOUNT, PASSWORD, SESSION_INDEX), "[1] 0x01 login")

        # 2. disconnect flag=0 (native: deletes the record; rewrite answers 0).
        ask(owner, with_window(P.build_disconnect(SESSION_INDEX, ACCOUNT, 0, ECHO)), "[2] 0x02 flag=0 (pre-clean)")

        # 3. restore -- the shared record-creating leg.
        ask(owner, with_window(bytes(_restore_frame(ACCOUNT, SESSION_INDEX, 20))), "[3] 0x40 restore")

        # 4. move with the hostile window.
        reply_stamp = None
        owner.sendall(frame_move(20, 21))
        for frame in drain_all(owner, 1.2):
            print("  [4] 0x03 move -> " + describe(frame))
            if len(frame) >= 0x48 and frame[2] == 0x03 and frame[43] == 1:
                reply_stamp = frame[52:68]

        # 5. reconnect carrying the real ticket ([52..68) of the 0x03 reply).
        if reply_stamp:
            ask(owner, frame_reconnect(reply_stamp), "[5] 0x04 reconnect(real ticket)")

        # 6. disconnect while the record exists, hostile window.
        ask(owner, with_window(P.build_disconnect(SESSION_INDEX, ACCOUNT, 0, ECHO)), "[6] 0x02 flag=0 (record)")

        # 7-9. the wrong-ticket probe on a freshly created move state: does the
        # native answer 4 like the rewrite, or close without a reply?
        ask(owner, with_window(bytes(_restore_frame(ACCOUNT, SESSION_INDEX, 20))), "[7] 0x40 restore (again)")
        owner.sendall(frame_move(20, 21))
        for frame in drain_all(owner, 1.2):
            print("  [8] 0x03 move (again) -> " + describe(frame))
        ask(owner, frame_reconnect(bytes(range(16))), "[9] 0x04 reconnect(WRONG ticket)")

        # 10. cleanup: disconnect so MEMB_STAT falls back to ConnectStat=0.
        ask(owner, with_window(P.build_disconnect(SESSION_INDEX, ACCOUNT, 0, ECHO)), "[10] 0x02 flag=0 (cleanup)")
    finally:
        owner.close()
        target.close()
        time.sleep(0.3)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ports", default="55975,55985")
    arguments = parser.parse_args()
    for spec in arguments.ports.split(","):
        if ":" in spec:
            port_text, label = spec.split(":", 1)
        else:
            port_text, label = spec, "native" if spec == "55975" else "rewrite"
        run_side(int(port_text), label)
    return 0


if __name__ == "__main__":
    sys.exit(main())
