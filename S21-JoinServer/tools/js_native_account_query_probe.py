#!/usr/bin/env python3
"""What does head 0x30 (account query) actually answer on the wire?

    python S21-JoinServer/tools/js_native_account_query_probe.py

This is the last head without a live capture (2026-11-05 state: 真机已覆盖 11
个头，0x30 未真机采 -- JoinServer_协议与取证手册.md line 31). Run the isolated
native (build/js_native_ab, port 55975) and this repository's rewrite
(build/js_rewrite_ab/JoinServerAb.ini, port 55985) against the same scratch
database and compare side by side.

Static knowledge being verified (recovered.c:7386-7403 / C-36):
  * the queried account is read from frame [3..13];
  * a hit pushes ONE 40B `C1 28 42` to the *owning* slot (the registered server
    whose code equals the record's server code), never back to the sender;
  * no record / no owner connection => completely silent.

What only a live run can settle:
  1. does the notification carry the record's account (normalised) or the
     raw query window (uppercase + bytes after NUL preserved)?
  2. which UserIndex lands at [4..5] (the one the login request carried?);
  3. the residual bytes ([3], [17..24)) the native leaves in the 40B frame;
  4. whether the sender really gets nothing, not even for its own account.

Wire side effects on the SCRATCH database only (jsabot/amon, MD5Encryption=0):
  * 0x01 success writes MEMB_STAT (ConnectStat=1) -- cleaned by the trailing
    head 0x02, and verified symmetrically after both sides run;
  * heads 0x00 occupy two slots of the 400-entry table while the probe runs.
    Keep the delivery JoinServer (55970) out of this: use the isolated copy.
"""
from __future__ import annotations

import argparse
import socket
import sys
import time

sys.path.insert(0, __file__.rsplit("\\", 1)[0])
import js_native_login_echo_probe as P

ACCOUNT = "jsabot"
PASSWORD = "amon"
ABSENT = "jszzabsent"
SESSION_INDEX = 0x1234


def frame_account_query(account: bytes) -> bytes:
    """head 0x30 request: account window at [3..13], no other fields."""
    buf = bytearray(0x0E)
    buf[0], buf[1], buf[2] = 0xC1, 0x0E, 0x30
    buf[3:3 + len(account)] = account
    return bytes(buf)


def window(account: str, tail: bytes = b"") -> bytes:
    raw = account.encode("ascii") + b"\x00" + tail
    return raw[:11].ljust(11, b"\x00")


def open_gs(port: int, name: str, code: int) -> socket.socket:
    sock = socket.create_connection(("127.0.0.1", port), timeout=8)
    sock.sendall(P.build_registration(name, code, port, 1))
    time.sleep(0.35)
    P.drain(sock)
    return sock


def drain_both(a: socket.socket, b: socket.socket, quiet: float = 1.0) -> list[tuple[str, bytes]]:
    """Collect whatever arrives on either connection within `quiet` seconds."""
    captured: list[tuple[str, bytes]] = []
    deadline = time.time() + quiet
    a.settimeout(0.3)
    b.settimeout(0.3)
    while time.time() < deadline:
        for label, sock in (("A", a), ("B", b)):
            try:
                chunk = sock.recv(65536)
            except (TimeoutError, OSError):
                continue
            if chunk:
                captured.append((label, chunk))
    return captured


def describe(frame: bytes) -> str:
    if len(frame) >= 0x28 and frame[2] == 0x42:
        return ("C1 28 42 40B: [3]=%02X [4..5]=%s [6..16]=%r [17..24]=%s [24..32]=%s [32]=%d | full=%s"
                % (frame[3], frame[4:6].hex(" "), P.readable(frame[6:17]),
                   frame[17:24].hex(" "), frame[24:32].hex(" "), frame[32],
                   frame.hex(" ")))
    if len(frame) > 46 and frame[2] == 0x01:
        return ("C1 50 01 80B login reply: [6..16]=%r [46]=%d"
                % (P.readable(frame[6:17]), frame[46]))
    if len(frame) >= 33 and frame[2] == 0x02:
        return ("C1 28 02 40B disconnect reply: result[32]=%d"
                % frame[32])
    return "%dB sub=%02X: %s" % (len(frame), frame[2] if len(frame) > 2 else 0, frame.hex(" "))


def run_side(port: int, label: str) -> None:
    print("\n##### " + label + " :" + str(port))
    try:
        owner = open_gs(port, "ABGS1", 20)   # would-be owning slot (code 20)
        asker = open_gs(port, "ABGS2", 21)   # the connection that asks
    except OSError as error:
        print("  connect failed: " + str(error))
        return
    try:
        # 1. absent account: both sides must stay silent.
        asker.sendall(frame_account_query(window(ABSENT)))
        quiet = drain_both(owner, asker)
        print("  [1] absent account from B      -> %s" % (quiet or "SILENT on both"))

        # 2. login on A (plaintext mode, scratch DB): record owner = code 20.
        owner.sendall(P.build_login(ACCOUNT, PASSWORD, SESSION_INDEX))
        for frame in drain_all(owner, 1.2):
            print("  [2] login reply on A           -> " + describe(frame))

        # 3. query from B for the live account: owner A gets the notification.
        asker.sendall(frame_account_query(window(ACCOUNT)))
        quiet = drain_both(owner, asker)
        for who, frame in quiet:
            print("  [3] live query from B          -> on %s: %s" % (who, describe(frame)))
        if not quiet:
            print("  [3] live query from B          -> SILENT on both")

        # 4. uppercase + NUL + tail in the query window: which spelling is echoed?
        asker.sendall(frame_account_query(b"JsAbOt\x00\xAA\xBB\xCC"))
        quiet = drain_both(owner, asker)
        for who, frame in quiet:
            print("  [4] mixed-case query from B    -> on %s: %s" % (who, describe(frame)))
        if not quiet:
            print("  [4] mixed-case query from B    -> SILENT on both")

        # 5. the owner asks about itself.
        owner.sendall(frame_account_query(window(ACCOUNT)))
        quiet = drain_both(owner, asker)
        for who, frame in quiet:
            print("  [5] self query from A          -> on %s: %s" % (who, describe(frame)))
        if not quiet:
            print("  [5] self query from A          -> SILENT on both")

        # 6. cleanup: disconnect so MEMB_STAT falls back to ConnectStat=0.
        owner.sendall(P.build_disconnect(SESSION_INDEX, ACCOUNT, 0, 0x1122334455667788))
        for frame in drain_all(owner, 1.0):
            print("  [6] disconnect reply on A      -> " + describe(frame))
    finally:
        owner.close()
        asker.close()
        time.sleep(0.3)


def split_frames(buffer: bytes) -> list[bytes]:
    """Slice a TCP segment into C1/C2 frames using each [1] length byte."""
    frames: list[bytes] = []
    offset = 0
    while offset + 3 <= len(buffer):
        if buffer[offset] not in (0xC1, 0xC2, 0xC3):
            break
        size = buffer[offset + 1]
        if size < 3 or offset + size > len(buffer):
            frames.append(buffer[offset:])
            break
        frames.append(buffer[offset:offset + size])
        offset += size
    return frames


def drain_all(sock: socket.socket, quiet: float) -> list[bytes]:
    frames: list[bytes] = []
    deadline = time.time() + quiet
    sock.settimeout(0.3)
    while time.time() < deadline:
        try:
            chunk = sock.recv(65536)
        except (TimeoutError, OSError):
            continue
        if chunk:
            frames.extend(split_frames(chunk))
    return frames


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ports", default="55975,55985",
                        help="comma list of 'port:label' or plain ports (default both A/B sides)")
    arguments = parser.parse_args()
    for spec in arguments.ports.split(","):
        if ":" in spec:
            port_text, label = spec.split(":", 1)
        else:
            port_text, label = spec, "native" if spec == "55975" else "rewrite"
        run_side(int(port_text), label)
    print("\nDB cross-check after both sides:")
    print("  sqlcmd -S localhost,1433 -E -d MuJsAB_f76fde3f358c47ee "
          "-Q \"SELECT memb___id, ConnectStat, ServerName FROM MEMB_STAT\"")
    print("  expect one row jsabot/0/... on both sides (login wrote 1, disconnect restored 0).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
