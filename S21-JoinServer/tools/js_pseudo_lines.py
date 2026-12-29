#!/usr/bin/env python3
"""Map JoinServer pseudocode line numbers back to their enclosing function.

The JS gap ledger cites evidence as `C:<line>` into
S21/_s21_re/dumps/JoinServer/JoinServer_recovered.c but several rows only say
"line N of some unknown function", which is why those rows stayed open. This
walks the file once, records every function header (Ghidra emits
`/* FUN_x @ addr */` above each body), and answers line -> function.
"""
from __future__ import annotations

import argparse
import io
import re
from pathlib import Path

RECOVERED = (
    Path(__file__).resolve().parents[2]
    / "S21" / "_s21_re" / "dumps" / "JoinServer" / "JoinServer_recovered.c"
)
HEADER = re.compile(r"/\*\s*(FUN_[0-9a-fA-F]+|[\w:~<>]+)\s*@\s*([0-9a-fA-F]{6,16})\s*\*/")


def index(path: Path) -> list[tuple[int, str, str]]:
    marks: list[tuple[int, str, str]] = []
    with io.open(path, encoding="utf-8", errors="replace") as stream:
        for number, line in enumerate(stream, start=1):
            match = HEADER.search(line)
            if match:
                marks.append((number, match.group(1), match.group(2)))
    return marks


def owner(marks, line: int):
    best = None
    for number, name, address in marks:
        if number <= line:
            best = (number, name, address)
        else:
            break
    return best


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lines", nargs="+", type=int, help="C: line numbers to resolve")
    parser.add_argument("--window", type=int, default=0, help="also print N lines around each hit")
    parser.add_argument("--source", type=Path, default=RECOVERED)
    arguments = parser.parse_args()

    marks = index(arguments.source)
    body = arguments.source.read_text(encoding="utf-8", errors="replace").split("\n")
    print("# %s: %d lines, %d function headers" % (arguments.source.name, len(body), len(marks)))
    for line in arguments.lines:
        found = owner(marks, line)
        where = "%s @ %s (header line %d)" % (found[1], found[2], found[0]) if found else "outside any header"
        print("\n== C:%d -> %s" % (line, where))
        if arguments.window:
            low = max(0, line - 1 - arguments.window)
            high = min(len(body), line + arguments.window)
            for number in range(low, high):
                print("  %5d| %s" % (number + 1, body[number]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
