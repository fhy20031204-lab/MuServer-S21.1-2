#!/usr/bin/env python3
"""WZMD5 independent oracle for the S21 JoinServer login branch (gap G1).

Recomputes the MD5-with-custom-IV digest that native ``sub_140001550`` produces,
seeding the four state words from the key table read **out of the unpacked
binary** rather than from any reference source, then compares the result against
the golden vectors pinned in ``S21-JoinServer/src/WzMd5SelfTest.cs`` and against
the table embedded in ``S21-JoinServer/src/WzMd5.cs``.

Why this exists: the rewrite's key table was imported from the S13 reference, and
a self-test whose expected values were produced by the same code under test proves
nothing. This script takes its inputs from two independent places -- the PE file
and the C# source -- so agreement is real evidence.

    python S21-JoinServer/tools/js_wzmd5_oracle.py [--exe dump/unpacked_JoinServer.exe]

Exit 0 = every check passed. The binary is not tracked in git (17 MB); when it is
missing the table comparison is skipped and the algorithm check still runs against
the embedded table.
"""

import argparse
import hashlib
import re
import struct
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SRC_TABLE = REPO / "S21-JoinServer/src/WzMd5.cs"
SRC_SELFTEST = REPO / "S21-JoinServer/src/WzMd5SelfTest.cs"

# VA of native dword_1400220B0 and the section that maps it
# (section VA 0x14001F000..0x14002C000 -> raw 0x1DA00..0x29200).
TABLE_VA = 0x1400220B0
TABLE_SECTION_VA = 0x14001F000
TABLE_SECTION_RAW = 0x1DA00
TABLE_DWORDS = 1024

GOLDEN = [
    ("password-123456", "tester", "D48703DD41766790812C58AB61661779"),
    ("1111", "1111", "223117F560D2F62F8DDAB8D731D89A01"),
    ("secret", "PlayerOne", "96C9EE5932BA5C587F0AD8E475108771"),
]
ACCOUNT_KEYS = [("1111", 110), ("tester", 65), ("PlayerOne", 121)]


def read_table_from_exe(path: Path) -> list[int]:
    with path.open("rb") as handle:
        blob = handle.read()
    offset = TABLE_VA - TABLE_SECTION_VA + TABLE_SECTION_RAW
    return list(struct.unpack_from("<%dI" % TABLE_DWORDS, blob, offset))


def read_table_from_source(path: Path) -> list[int]:
    text = path.read_text(encoding="utf-8")
    start = text.index("Md5KeyVal =")
    body = text[start:text.index("];", start)]
    values = [int(x, 16) for x in re.findall(r"0x([0-9A-Fa-f]{8})", body)]
    if len(values) != TABLE_DWORDS:
        raise SystemExit("WzMd5.cs table has %d entries, expected %d" % (len(values), TABLE_DWORDS))
    return values


def account_key(account: str) -> int:
    # native sub_14000B0D0: v62 = SUM(account[i] + 17); key = (u8)(v62 - 17*len - 86)
    lowered = account.lower()
    total = sum((ord(ch) + 17) for ch in lowered)
    return (total - 17 * len(lowered) - 86) & 0xFF


def _md5(message: bytes, state: tuple[int, int, int, int]) -> bytes:
    k = [int(abs(__import__("math").sin(i + 1)) * (2**32)) & 0xFFFFFFFF for i in range(64)]
    shifts = [
        7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22,
        5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20,
        4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23,
        6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21,
    ]
    padded = message + b"\x80"
    while len(padded) % 64 != 56:
        padded += b"\x00"
    padded += struct.pack("<Q", (len(message) * 8) & 0xFFFFFFFFFFFFFFFF)

    a, b, c, d = state
    for chunk_start in range(0, len(padded), 64):
        words = struct.unpack_from("<16I", padded, chunk_start)
        aa, bb, cc, dd = a, b, c, d
        for i in range(64):
            if i < 16:
                f = (bb & cc) | (~bb & 0xFFFFFFFF & dd)
                g = i
            elif i < 32:
                f = (dd & bb) | (~dd & 0xFFFFFFFF & cc)
                g = (5 * i + 1) % 16
            elif i < 48:
                f = bb ^ cc ^ dd
                g = (3 * i + 5) % 16
            else:
                f = cc ^ (bb | (~dd & 0xFFFFFFFF))
                g = (7 * i) % 16
            f = (f + aa + k[i] + words[g]) & 0xFFFFFFFF
            aa, dd, cc, bb = dd, cc, bb, (bb + ((f << shifts[i]) | (f >> (32 - shifts[i])))) & 0xFFFFFFFF
        a = (a + aa) & 0xFFFFFFFF
        b = (b + bb) & 0xFFFFFFFF
        c = (c + cc) & 0xFFFFFFFF
        d = (d + dd) & 0xFFFFFFFF
    return struct.pack("<4I", a, b, c, d)


def wzmd5(password: str, account: str, table: list[int]) -> str:
    index = account_key(account)
    seed = tuple(table[index * 4 + n] for n in range(4))
    return _md5(password.encode("utf-8"), seed).hex().upper()


def standard_md5(message: bytes) -> bytes:
    return _md5(message, (0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--exe", default="dump/unpacked_JoinServer.exe")
    args = parser.parse_args()

    failures: list[str] = []

    def check(label: str, ok: bool, detail: str = "") -> None:
        print(("  ok   " if ok else "  FAIL ") + label + (" " + detail if detail else ""))
        if not ok:
            failures.append(label)

    embedded = read_table_from_source(SRC_TABLE)

    # 1. The MD5 core itself must agree with hashlib when the IV is standard.
    for probe in [b"", b"abc", b"password-123456", bytes((i * 37 + 11) & 0xFF for i in range(55))]:
        check(
            "standard-IV core matches hashlib (len=%d)" % len(probe),
            standard_md5(probe) == hashlib.md5(probe).digest(),
        )

    # 2. Key index derivation.
    for account, expected in ACCOUNT_KEYS:
        check("account key %s -> %d" % (account, expected), account_key(account) == expected)

    # 3. Golden vectors, using the table embedded in the C# source.
    for password, account, expected in GOLDEN:
        got = wzmd5(password, account, embedded)
        check("golden %s/%s -> %s" % (account, password, expected), got == expected, "got " + got)

    # 4. The embedded table must be the binary's table, byte for byte.
    exe = REPO / args.exe
    if exe.is_file():
        binary = read_table_from_exe(exe)
        mismatch = [i for i in range(TABLE_DWORDS) if binary[i] != embedded[i]]
        check(
            "key table is the native one (%d dwords @ %s)" % (TABLE_DWORDS, hex(TABLE_VA)),
            not mismatch,
            "first mismatch @%d: bin %s != src %s" % (mismatch[0], hex(binary[mismatch[0]]), hex(embedded[mismatch[0]]))
            if mismatch
            else "sha256 " + hashlib.sha256(struct.pack("<1024I", *binary)).hexdigest()[:16],
        )
    else:
        print("  SKIP key-table-vs-binary (%s not present, binary is gitignored)" % args.exe)

    print("WZMD5 ORACLE " + ("PASSED" if not failures else "FAILED: " + ", ".join(failures)))
    return 0 if not failures else 1


if __name__ == "__main__":
    sys.exit(main())
