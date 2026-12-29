#!/usr/bin/env python3
"""Read fixed VA windows out of the unpacked native JoinServer PE (read-only).

The JoinServer gap ledger keeps several evidence items that are decided by a
constant sitting in .rdata/.data rather than by control flow: the four 4-byte
keyword comparison windows of the CMemScript loaders, and the ``*`` sentinel
float. This tool resolves a VA through the section table and prints it as raw
bytes plus u32 / float / C-string views so those rows can be closed from the
dump itself.

Usage:
    python S21-JoinServer/tools/js_native_va_read.py 0x1400231fc 0x14002602c:16
"""
from __future__ import annotations

import argparse
import struct
import sys
from pathlib import Path

DEFAULT_PE = Path(__file__).resolve().parents[2] / "dump" / "unpacked_JoinServer.exe"


def sections(data: bytes) -> tuple[int, list[tuple[str, int, int, int, int]]]:
    dos_pe = struct.unpack_from("<I", data, 0x3C)[0]
    count = struct.unpack_from("<H", data, dos_pe + 6)[0]
    optional_size = struct.unpack_from("<H", data, dos_pe + 16)[0]
    image_base = struct.unpack_from("<Q", data, dos_pe + 0x18 + 0x18)[0]
    table = dos_pe + 24 + optional_size
    out = []
    for index in range(count):
        entry = table + index * 40
        name = data[entry:entry + 8].rstrip(b"\x00").decode("latin1", "replace")
        virtual_size, virtual_address, raw_pointer, raw_size = struct.unpack_from("<IIII", data, entry + 8)
        out.append((name, image_base + virtual_address, virtual_size, raw_pointer, raw_size))
    return image_base, out


def read_at(data: bytes, table, va: int, size: int) -> list[tuple[str, bytes]]:
    """Every section covering the VA.

    The unpacked JoinServer image declares overlapping sections (the Themida
    leftovers keep one virtual range mapped from two raw ranges), so a single
    match would silently pick whichever copy came first.
    """
    hits = []
    for name, base, virtual_size, raw_pointer, raw_size in table:
        if base <= va < base + max(virtual_size, raw_size):
            start = raw_pointer + (va - base)
            hits.append((name, data[start:start + size]))
    return hits


def describe(blob: bytes) -> str:
    if len(blob) < 4:
        return "unreadable"
    word = struct.unpack_from("<I", blob)[0]
    single = struct.unpack_from("<f", blob)[0]
    text = blob.split(b"\x00")[0].decode("latin1", "replace")
    return "u32=%d(%#x) float=%.9g cstr=%r bytes=%s" % (
        word, word, single, text, blob[:len(blob)].hex(" "))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("targets", nargs="+", help="VA, optionally VA:size")
    parser.add_argument("--pe", type=Path, default=DEFAULT_PE)
    arguments = parser.parse_args()

    data = arguments.pe.read_bytes()
    image_base, table = sections(data)
    print("PE=%s image_base=%#x" % (arguments.pe.name, image_base))
    for target in arguments.targets:
        va_text, _, size_text = target.partition(":")
        va = int(va_text, 16)
        size = int(size_text, 0) if size_text else 32
        name, blob = read_at(data, table, va, size)
        print("VA %#018x [%s] %s" % (va, name, describe(blob)))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
