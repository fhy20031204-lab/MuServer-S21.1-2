#!/usr/bin/env python3
"""Reproducibly export dispatcher top-level heads from IDA pseudocode JSON.

This is an offline parser: it never connects to IDA. Nested switches are emitted
as sub-branches of their owning head, not as dispatcher heads. Every branch,
including no-call/no-SQL branches and default branches, is retained.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
from pathlib import Path
from typing import Any

PARSER_VERSION = "1"
DEFAULT_SWITCH = re.compile(r"switch\s*\(\s*\*\s*\(\s*_BYTE\s*\*\s*\)\s*\(\s*[^)]*?\+\s*(\d+)\s*\)\s*\)", re.I)
CASE_LABEL = re.compile(r"\bcase\s+(0x[0-9a-f]+|\d+)\s*:", re.I)
DEFAULT_LABEL = re.compile(r"\bdefault\s*:", re.I)
SWITCH_TOKEN = re.compile(r"\bswitch\b", re.I)
CALL_TOKEN = re.compile(r"\b(sub_[0-9a-f]+)\s*\(", re.I)
STRING_TOKEN = re.compile(r'"((?:\\.|[^"\\])*)"', re.S)
SQL_HINT = re.compile(r"\b(SELECT|INSERT|UPDATE|DELETE|EXEC(?:UTE)?|CALL|WZ_[A-Z0-9_]+)\b", re.I)


def mask_noncode(text: str) -> str:
    """Replace comments/string contents with spaces while preserving offsets."""
    chars = list(text)
    i, n = 0, len(text)
    while i < n:
        if text.startswith("//", i):
            j = text.find("\n", i + 2)
            j = n if j < 0 else j
            for k in range(i, j):
                chars[k] = " "
            i = j
        elif text.startswith("/*", i):
            j = text.find("*/", i + 2)
            j = n if j < 0 else j + 2
            for k in range(i, j):
                if chars[k] != "\n":
                    chars[k] = " "
            i = j
        elif text[i] == '"':
            j = i + 1
            while j < n:
                if text[j] == "\\":
                    j += 2
                elif text[j] == '"':
                    j += 1
                    break
                else:
                    j += 1
            for k in range(i, min(j, n)):
                if chars[k] != "\n":
                    chars[k] = " "
            i = j
        else:
            i += 1
    return "".join(chars)


def matching_brace(code: str, opening: int) -> int:
    if opening < 0 or code[opening] != "{":
        raise ValueError("switch body opening brace not found")
    depth = 0
    for i in range(opening, len(code)):
        if code[i] == "{":
            depth += 1
        elif code[i] == "}":
            depth -= 1
            if depth == 0:
                return i
    raise ValueError("unbalanced switch braces")


def direct_labels(code: str, start: int, end: int) -> list[tuple[int, str, str]]:
    """Return case/default labels at the switch body's direct brace depth."""
    labels: list[tuple[int, str, str]] = []
    depth = 0
    i = start
    while i < end:
        if code[i] == "{":
            depth += 1
            i += 1
            continue
        if code[i] == "}":
            depth -= 1
            i += 1
            continue
        if depth == 1:
            m = CASE_LABEL.match(code, i)
            if m:
                labels.append((i, "case", m.group(1)))
                i = m.end()
                continue
            m = DEFAULT_LABEL.match(code, i)
            if m:
                labels.append((i, "default", "default"))
                i = m.end()
                continue
        i += 1
    return labels


def decode_c_string(value: str) -> str:
    # Preserve unknown C escapes literally; decode common IDA output escapes.
    return re.sub(r"\\([\\\"nrt])", lambda m: {"\\": "\\", '"': '"', "n": "\n", "r": "\r", "t": "\t"}[m.group(1)], value)


def extract_calls_and_sql(segment: str) -> tuple[list[str], list[str]]:
    code = mask_noncode(segment)
    calls = sorted({m.group(1) for m in CALL_TOKEN.finditer(code)}, key=str.lower)
    sql: list[str] = []
    for m in STRING_TOKEN.finditer(segment):
        value = decode_c_string(m.group(1))
        if SQL_HINT.search(value) and value not in sql:
            sql.append(value)
    return calls, sql


def switch_at(code: str, token_pos: int) -> tuple[int, int, int]:
    paren = code.find("(", token_pos)
    if paren < 0:
        raise ValueError("switch expression missing opening parenthesis")
    depth, close = 0, -1
    for i in range(paren, len(code)):
        if code[i] == "(":
            depth += 1
        elif code[i] == ")":
            depth -= 1
            if depth == 0:
                close = i
                break
    if close < 0:
        raise ValueError("unbalanced switch expression")
    opening = code.find("{", close)
    if opening < 0:
        raise ValueError("switch body missing")
    return opening, matching_brace(code, opening), close


def parse_dispatcher(pseudocode: str, address: str) -> dict[str, Any]:
    code = mask_noncode(pseudocode)
    # Dispatcher head is the switch on the packet's head byte. Keep this
    # explicit to avoid accidentally promoting a nested sub-switch.
    candidates: list[tuple[int, int, int, int]] = []
    for m in SWITCH_TOKEN.finditer(code):
        expr_end = code.find("{", m.end())
        if expr_end < 0:
            continue
        expression = code[m.end():expr_end]
        match = DEFAULT_SWITCH.search("switch" + expression)
        if match and int(match.group(1)) == 8:
            candidates.append((m.start(), expr_end, matching_brace(code, expr_end), int(match.group(1))))
    if not candidates:
        raise ValueError("packet head switch not found")
    # Packet head dispatch in this target reads byte offset 8. Other switches,
    # especially packet subhead offset 6, must never be promoted to heads.
    _, outer_open, outer_close, head_offset = candidates[0]
    heads = direct_labels(code, outer_open, outer_close)
    if not heads:
        raise ValueError("head switch contains no direct case/default labels")

    leaves: list[dict[str, Any]] = []
    for index, (pos, kind, value) in enumerate(heads):
        next_pos = heads[index + 1][0] if index + 1 < len(heads) else outer_close
        raw_head_segment = pseudocode[pos:next_pos]
        head_segment = code[pos:next_pos]
        head = int(value, 0) if kind == "case" else None
        # A nested switch is a sub-dispatch only if it occurs in this head arm.
        sub_switches = []
        for sw in SWITCH_TOKEN.finditer(head_segment):
            swpos = pos + sw.start()
            if swpos <= pos:  # excludes the outer dispatcher switch token
                continue
            # We consider direct lexical nested switches, and parse their own
            # direct labels. Nested switches inside a sub arm are not promoted.
            open_at, close_at, _ = switch_at(code, swpos)
            if open_at < next_pos and close_at < next_pos:
                sub_switches.append((swpos, open_at, close_at))
        if sub_switches:
            swpos, sub_open, sub_close = sub_switches[0]
            labels = direct_labels(code, sub_open, sub_close)
            if labels:
                for j, (subpos, subkind, subvalue) in enumerate(labels):
                    subnext = labels[j + 1][0] if j + 1 < len(labels) else sub_close
                    segment = pseudocode[subpos:subnext]
                    calls, sql = extract_calls_and_sql(segment)
                    leaves.append({"head": f"0x{head:02X}" if head is not None else "default", "sub": f"0x{int(subvalue, 0):02X}" if subkind == "case" else "default", "head_offset": head_offset, "calls": calls, "sql": sql})
                # Preserve code in the outer arm outside the sub-switch too,
                # such as pre/post-dispatch work, as an explicit branch.
                before = pseudocode[pos:swpos]
                after = pseudocode[sub_close + 1:next_pos]
                extra = before + "\n" + after
                calls, sql = extract_calls_and_sql(extra)
                if calls or sql:
                    leaves.append({"head": f"0x{head:02X}" if head is not None else "default", "sub": "<outer>", "head_offset": head_offset, "calls": calls, "sql": sql})
            else:
                calls, sql = extract_calls_and_sql(raw_head_segment)
                leaves.append({"head": f"0x{head:02X}" if head is not None else "default", "sub": "-", "head_offset": head_offset, "calls": calls, "sql": sql})
        else:
            calls, sql = extract_calls_and_sql(raw_head_segment)
            leaves.append({"head": f"0x{head:02X}" if head is not None else "default", "sub": "-", "head_offset": head_offset, "calls": calls, "sql": sql})
    return {"schema": "ds-dispatcher-headmap/v1", "dispatcher_address": address, "head_offset": head_offset,
            "method_limits": ["Offline pseudocode structural parse; indirect control flow, goto/fallthrough, and SQL-to-branch attribution may not be reconstructed perfectly."],
            "leaves": leaves}


def load_dispatcher(path: Path, requested: str | None) -> tuple[str, str]:
    raw = path.read_bytes()
    obj = json.loads(raw.decode("utf-8-sig"))
    if isinstance(obj, dict) and "addr" in obj and "code" in obj:
        return str(obj["addr"]), str(obj["code"])
    if not isinstance(obj, dict):
        raise ValueError(f"{path} must be an IDA function map object")
    target = (requested or "").lower().removeprefix("0x")
    matches = [(k, v) for k, v in obj.items() if (not target or k.lower().removeprefix("0x") == target)
               and (isinstance(v, str) or isinstance(v, dict) and "code" in v)]
    if len(matches) != 1:
        raise ValueError(f"expected exactly one matching function in {path}, found {len(matches)}")
    key, fn = matches[0]
    if isinstance(fn, str):
        return str(key), fn
    return str(fn.get("addr", key)), str(fn["code"])


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path, help="IDA pseudo JSON function object or shard JSON directory")
    parser.add_argument("--dispatcher-address", help="function address/name when reading a shard/dictionary")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    files = sorted(args.input.glob("shard_*.json")) if args.input.is_dir() else [args.input]
    if not files:
        parser.error("no shard_*.json files found")
    for file in files:
        try:
            address, code = load_dispatcher(file, args.dispatcher_address)
            result = parse_dispatcher(code, address)
            digest = hashlib.sha256(file.read_bytes()).hexdigest()
            result["evidence"] = {"input": str(file.resolve()), "sha256": digest, "parser_version": PARSER_VERSION}
            args.output.parent.mkdir(parents=True, exist_ok=True)
            args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
            print(f"exported {len(result['leaves'])} leaves dispatcher={address} sha256={digest} output={args.output}")
            return 0
        except (ValueError, KeyError, json.JSONDecodeError) as exc:
            if not args.input.is_dir():
                raise SystemExit(f"error: {exc}")
    raise SystemExit("error: dispatcher not found or not parseable in any input shard")


if __name__ == "__main__":
    raise SystemExit(main())
