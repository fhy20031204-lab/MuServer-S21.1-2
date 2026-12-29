#!/usr/bin/env python3
"""Ask the live native JoinServer what it echoes in login-response [6..16].

Why this exists: the Ghidra pseudocode of `FUN_14000B0D0` reads like the account
buffer is overwritten in place by a `std::ctype<char>::is_` result before the
response is built (`C:7601-7623`), while IDA's instruction stream shows
`movzx edx, bl` (byte used as the *mask*) and `mov [rdi], al` (bool stored back).
The ledger and 技术手册 both assume `[6..16]` carries the account. Only a real
response settles whether the native echoes the request bytes verbatim, echoes a
stored/DB value, or emits zero-or-one bytes — and that answer decides whether
`JoinProtocol.NormalizeAccount` (ToLowerInvariant) on the response field is a
defect.

Read-only ONLY on the refusal branches (corrected by a live A/B on 2026-11-05):
a wrong password or an absent account writes nothing, but when the password
matches (answer `[46]=1`) the native writes MEMB_STAT immediately -- ConnectStat=1,
ServerName=<the owning slot's name>, IP empty, ConnectTM=now, HWID=reported -- and
the answer then carries the same field set as the 0x40 success frame (AccountIndex,
the ChangePersonalCode-selected credential column, bloc_code, memb_guid, AccountLevel,
expiry text). Keep the default deliberately-wrong password against any shared
database; aim a matching password only at the scratch AB database (`MuJsAB_*`).

⚠ Not side-effect free on the wire: head 0x00 occupies a slot in the running
native's 400-entry table, makes it replay the service list back, and the slot's
removal on disconnect broadcasts a server-offline frame to whatever GameServers
are attached at that moment. That is why `--server-code` defaults to 255 (far
outside the shipped 19/20 range) and why this belongs on a dedicated native
instance, not one carrying players. `--no-register` skips the slot entirely.

Answer recorded 2026-11-05 on the live native: `[6..16]` is the **lower-cased
request** account (`RoBoT` -> `robot`, and a non-existent `ZzZqUeRy` ->
`zzzquery`), so the decompiler's `mov [rdi], al` rendering of that ctype loop is
wrong and the rewrite's `NormalizeAccount` on the echo is native-aligned.

Usage:
    python S21-JoinServer/tools/js_native_login_echo_probe.py            # RoBoT
    python S21-JoinServer/tools/js_native_login_echo_probe.py --account MixedCase
"""
from __future__ import annotations

import argparse
import socket
import struct
import sys
from pathlib import Path

HEAD_LOGIN = 0x01
RESPONSE_LEN = 0x50
ACCOUNT_OFFSET = 6
ACCOUNT_BYTES = 11
PASSWORD_OFFSET = 0x11
PASSWORD_BYTES = 0x1B
HWID_OFFSET = 0x2C
HWID_BYTES = 0x4A
FLAG_OFFSET = 0x76
FRAME_LEN = FLAG_OFFSET + 1
RESULT_OFFSET = 46
USERINDEX_OFFSET = 4


def build_login(account: str, password: str, server_code: int,
                hwid: bytes = b"01234567-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01") -> bytes:
    frame = bytearray(FRAME_LEN)
    frame[0] = 0xC1
    frame[1] = FRAME_LEN
    frame[2] = HEAD_LOGIN
    frame[3] = 0x00
    struct.pack_into("<H", frame, USERINDEX_OFFSET, server_code)
    raw = account.encode("ascii", "ignore")[:ACCOUNT_BYTES - 1]
    frame[ACCOUNT_OFFSET:ACCOUNT_OFFSET + len(raw)] = raw
    secret = password.encode("ascii", "ignore")[:PASSWORD_BYTES - 1]
    frame[PASSWORD_OFFSET:PASSWORD_OFFSET + len(secret)] = secret
    # Canonical HWID shape (8 hex + 7 x '-'+8 hex = 71 chars): the native runs its
    # BanMacInfo lookup only for a well-formed id, and a 0x47-length id is what a
    # real GS reports.
    hardware = hwid[:HWID_BYTES - 1]
    frame[HWID_OFFSET:HWID_OFFSET + len(hardware)] = hardware
    # frame[FLAG_OFFSET] stays 0: do not set the skip-duplicate byte.
    return bytes(frame)


def readable(buffer: bytes) -> str:
    return repr(buffer.decode("latin1").split("\x00")[0]) if any(buffer) else "<all zero>"


def build_registration(name: str, server_code: int, port: int, declared_id: int = 1) -> bytes:
    """head 0x00 — the native dispatcher keys the login handler off the connection's
    registered slot (server code at [0x38..0x39]), so probe as a real GS would.
    `declared_id` is frame [3]: 台账 D-C7-2 says it is 申报值 with zero readers, so it is
    settable here to test that claim against the live native."""
    frame = bytearray(0x3A)
    frame[0] = 0xC1
    frame[1] = 0x3A
    frame[2] = 0x00
    frame[3] = declared_id & 0xFF
    struct.pack_into("<H", frame, 4, port)
    raw = name.encode("ascii", "ignore")[:0x30]
    frame[6:6 + len(raw)] = raw
    struct.pack_into("<H", frame, 0x38, server_code)
    return bytes(frame)


def drain(sock: socket.socket, limit: int = 8) -> list[bytes]:
    """Read whatever frames arrive, without assuming a declared length is trustworthy."""
    frames: list[bytes] = []
    sock.settimeout(2.0)
    for _ in range(limit):
        try:
            header = sock.recv(3)
        except (TimeoutError, socket.timeout):
            break
        if len(header) < 3:
            if header:
                frames.append(header)
            break
        declared = header[1]
        # For a C1/C2 frame the length byte is the WHOLE frame size including the
        # 3-byte header, so the body is declared-3 bytes (not declared-2).
        body = b""
        while len(body) < max(0, declared - 3):
            try:
                chunk = sock.recv(declared - 3 - len(body))
            except (TimeoutError, socket.timeout):
                break
            if not chunk:
                break
            body += chunk
        frames.append(header + body)
        if not body and declared > 3:
            break
    return frames


def build_disconnect(user_index: int, account: str, flag: int, stamp: int) -> bytes:
    """head 0x02. `flag` is the [0x30] byte: the native short-circuits on 1 (no record
    lookup, no SQL, no delete) and answers 40B with result 1 — C-19/D-JS-7."""
    frame = bytearray(0x31)
    frame[0] = 0xC1
    frame[1] = 0x31
    frame[2] = 0x02
    struct.pack_into("<H", frame, 4, user_index)
    raw = account.encode("ascii", "ignore")[:ACCOUNT_BYTES - 1]
    frame[ACCOUNT_OFFSET:ACCOUNT_OFFSET + len(raw)] = raw
    struct.pack_into("<Q", frame, 0x18, stamp)
    frame[0x30] = flag
    return bytes(frame)


def build_account_query(user_index: int, account: str, stamp: int) -> bytes:
    """head 0x05 — read-only (WZ_GetAccountLevel). The native echoes [4], [6], [0xd]
    and [0x18] back, so the frame has to reach 0x20 for those reads to be in bounds."""
    frame = bytearray(0x20)
    frame[0] = 0xC1
    frame[1] = 0x20
    frame[2] = 0x05
    struct.pack_into("<H", frame, 4, user_index)
    raw = account.encode("ascii", "ignore")[:ACCOUNT_BYTES - 1]
    frame[ACCOUNT_OFFSET:ACCOUNT_OFFSET + len(raw)] = raw
    struct.pack_into("<Q", frame, 0x18, stamp)
    return bytes(frame)


def build_user_count(current: int, maximum: int) -> bytes:
    """head 0x20 — updates the slot's counters and re-broadcasts C1 0C 40 (the native
    includes the reporter, so a self-echo is expected)."""
    frame = bytearray(0x0A)
    frame[0] = 0xC1
    frame[1] = 0x0A
    frame[2] = 0x20
    struct.pack_into("<H", frame, 4, current)
    struct.pack_into("<H", frame, 6, maximum)
    return bytes(frame)


def decode(frame: bytes) -> str:
    if len(frame) < 3:
        return "too short"
    sub = frame[2]
    if sub == 0x02 and len(frame) >= 33:
        return ("disconnect reply: [4..5]=%s [6..16]=%s [24..32]=%s result[32]=%d"
                % (frame[4:6].hex(" "), readable(frame[6:17]), frame[24:32].hex(" "), frame[32]))
    if sub == 0x05 and len(frame) >= 34:
        return ("account-level reply: [4..5]=%s [6..16]=%s [24..32]=%s level[32..34]=%d expire[34..54]=%s"
                % (frame[4:6].hex(" "), readable(frame[6:17]), frame[24:32].hex(" "),
                   struct.unpack_from("<H", frame, 32)[0], readable(frame[34:54])))
    if sub == 0x40:
        return "user-count broadcast: %s" % frame[3:].hex(" ")
    if sub == 0x01 and len(frame) > RESULT_OFFSET:
        return ("login reply: [4..5]=%s [6..16]=%s result[46]=%d"
                % (frame[4:6].hex(" "), readable(frame[6:17]), frame[RESULT_OFFSET]))
    if sub == 0x50:
        return ("server-info replay: ip=%s blob=%s"
                % (readable(frame[3:0x13]), frame[0x13:0x5D].hex(" ")))
    return "sub=%02X len=%d" % (sub, len(frame))


def run_suite(sock: socket.socket, cases: list[tuple[str, bytes]]) -> list[tuple[str, bytes]]:
    """Send each read-only case, then drain whatever the native answers."""
    captured: list[tuple[str, bytes]] = []
    for label, frame in cases:
        sock.sendall(frame)
        for reply in drain(sock, limit=6):
            captured.append((label, reply))
            print("  [%s ->] %s" % (label, decode(reply)))
            print("        hex: %s" % reply.hex(" "))
    return captured


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=55970)
    parser.add_argument("--account", default="RoBoT",
                        help="send a mixed-case spelling of an account that EXISTS in lower case")
    parser.add_argument("--password", default="definitely-wrong-on-purpose")
    parser.add_argument("--server-code", type=int, default=255)
    parser.add_argument("--server-name", default="ABPROBE")
    parser.add_argument("--timeout", type=float, default=6.0)
    parser.add_argument("--no-register", action="store_true",
                        help="skip the head-0x00 registration and send login on a bare socket")
    parser.add_argument("--suite", action="store_true",
                        help="after registering, drive the read-only heads (0x02 flag=1, 0x05, 0x20) "
                             "and capture the native replies as golden frames; skips the login probe")
    parser.add_argument("--hwid", default="",
                        help="override the reported HWID; a non-canonical shape is what D-JS-9 is about")
    parser.add_argument("--reg-id", type=int, default=1,
                        help="byte [3] of the head-0x00 registration frame (台账 says: declared value, "
                             "zero readers). Set it and watch C1 0C 40 [3] to falsify or confirm.")
    parser.add_argument("--probe-account", default="jszzabsent",
                        help="account used by --suite; must NOT exist, to keep the run free of DB writes")
    arguments = parser.parse_args()

    request = build_login(arguments.account, arguments.password, arguments.server_code,
                          arguments.hwid.encode("ascii", "ignore") if arguments.hwid
                          else b"01234567-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01")
    print("target      : %s:%d (native JoinServer)" % (arguments.host, arguments.port))
    print("request len : %d  head=%02X %02X %02X" % (len(request), request[0], request[1], request[2]))
    print("request[6..16] : %s  hex=%s"
          % (readable(request[ACCOUNT_OFFSET:ACCOUNT_OFFSET + ACCOUNT_BYTES]),
             request[ACCOUNT_OFFSET:ACCOUNT_OFFSET + ACCOUNT_BYTES].hex(" ")))

    with socket.create_connection((arguments.host, arguments.port), timeout=arguments.timeout) as sock:
        pre_frames: list[bytes] = []
        if not arguments.no_register:
            sock.sendall(build_registration(arguments.server_name, arguments.server_code,
                                             arguments.port, arguments.reg_id))
            pre_frames = drain(sock)
            print("registration replies : %s"
                  % ([frame.hex(" ") for frame in pre_frames] or "none"))
            for frame in pre_frames:
                if len(frame) > 2 and frame[2] == 0x50:
                    body = frame[3:]
                    print("")
                    print("== native C1 5D 50 replay frame (%d bytes) ==" % len(frame))
                    print("  header        : %s" % frame[:3].hex(" "))
                    print("  [3..0x13) IP  : %s  text=%s"
                          % (body[0:0x10].hex(" "), readable(body[0:0x10])))
                    print("  [0x13..0x5D)  : %s" % body[0x10:0x10 + 74].hex(" "))
                    print("     first 16 of blob: %s  text=%s"
                          % (body[0x10:0x20].hex(" "), readable(body[0x10:0x20])))
                    print("     tail 24 of blob : %s" % body[0x10 + 50:0x10 + 74].hex(" "))
                    print("  whole frame     : %s" % frame.hex(" "))
        if arguments.suite:
            absent = arguments.probe_account
            print("")
            print("== read-only native suite (account %r must not exist) ==" % absent)
            cases = [
                ("0x02 flag=1", build_disconnect(0x1234, absent, 1, 0x0011223344556677)),
                ("0x05 query", build_account_query(0x1234, absent, 0x0011223344556677)),
                ("0x20 count", build_user_count(7, 300)),
            ]
            for label, frame in cases:
                print("  request %s : %s" % (label, frame.hex(" ")))
            captured = run_suite(sock, cases)
            print("")
            print("captured replies : %d" % len(captured))
            return 0
        sock.sendall(request)
        frames = drain(sock)

    if not frames:
        print("NO RESPONSE at all (registration replies: %d)" % len(pre_frames))
        return 2
    for index, frame in enumerate(frames):
        print("frame %d : %s" % (index, frame.hex(" ")))
    response = next((frame for frame in frames if len(frame) > 2 and frame[2] == 0x01), frames[0])
    print("")
    print("chosen response : head=%02X len=%d sub=%02X (%d bytes)"
          % (response[0], response[1], response[2], len(response)))
    if len(response) <= RESULT_OFFSET:
        print("FRAME TOO SHORT for [46]/[6..16] — native answered %d bytes" % len(response))
        return 2

    echoed = response[ACCOUNT_OFFSET:ACCOUNT_OFFSET + ACCOUNT_BYTES]
    nonzero = [index for index, value in enumerate(echoed) if value]
    print("")
    print("== the three-way verdict ==")
    print("  result [46]        : 0x%02X (%d)" % (response[RESULT_OFFSET], response[RESULT_OFFSET]))
    print("  echo   [6..16] hex : %s" % echoed.hex(" "))
    print("  echo as text       : %s" % readable(echoed))
    print("  non-zero positions : %s" % (nonzero or "none -- every byte is 0x00"))
    lowered = arguments.account.lower().encode("ascii")
    uppered = arguments.account.upper().encode("ascii")
    original = arguments.account.encode("ascii")
    verdicts = [
        ("request verbatim (mixed case preserved)", original),
        ("lower-cased", lowered),
        ("upper-cased", uppered),
        ("bool-clobbered (0x00/0x01 only)", None),
    ]
    for label, expected in verdicts:
        if expected is None:
            if echoed and all(value in (0x00, 0x01) for value in echoed):
                print("  => matches: %s" % label)
        elif echoed.startswith(expected):
            print("  => matches: %s" % label)
    print("")
    print("note: a native answer of 'request verbatim' means our rewrite must stop")
    print("      running NormalizeAccount over the response field (it may still own")
    print("      the in-memory dictionary key).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
