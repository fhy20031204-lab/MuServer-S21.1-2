#!/usr/bin/env python3
"""Run the 0x30/0x04 save fixture against an already-running native DataServer.

This tool never starts/stops a service. It requires an explicit port, expected
native PID, and --unique-fixture. It inserts only one GUID-derived synthetic
account/character into the explicitly allowed MuOnline DB, then deletes only
rows it inserted using those exact keys. SQL credentials are loaded in-process
from the existing authorized A/B config and never printed or put in argv.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import socket
import struct
import subprocess
import sys
import time
import uuid

import ab_character_save_stage2 as core


def _fixed(value: str, length: int = 11) -> bytes:
    return value.encode("ascii").ljust(length, b"\0")


def _remap_fixtures(directory: Path, account: str, name: str) -> tuple[bytes, bytes, bytes]:
    select, before, after = core._load_fixtures(directory)
    select, before, after = (bytearray(x) for x in (select, before, after))
    for packet in (select, before, after):
        packet[12:23] = _fixed(account)
        if packet is select:
            packet[32:43] = _fixed(name)
        else:
            packet[23:34] = _fixed(name)
    return bytes(select), bytes(before), bytes(after)


def _native_listener(port: int, expected_pid: int) -> bool:
    # Read-only ownership check; never prints the process command line.
    ps = (
        "$c=Get-NetTCPConnection -State Listen -LocalPort " + str(port) + " -ErrorAction SilentlyContinue; "
        "if($null -eq $c){exit 2}; $ids=@($c | Select-Object -ExpandProperty OwningProcess -Unique); "
        "if($ids.Count -ne 1 -or $ids[0] -ne " + str(expected_pid) + "){exit 3}; "
        "$p=Get-CimInstance Win32_Process -Filter 'ProcessId = " + str(expected_pid) + "'; "
        "if($null -eq $p -or [IO.Path]::GetFileName($p.ExecutablePath) -ne 'DataServer.exe'){exit 4}; exit 0"
    )
    result = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", ps],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=8)
    return result.returncode == 0


def _columns(conn: core.Odbc, table: str) -> list[dict[str, object]]:
    if table not in {"Character", "AccountCharacter", "MasterSkillTree"}:
        raise ValueError("unexpected table")
    sql = (
        "SELECT c.name,t.name,c.is_nullable,c.is_identity,c.is_computed,"
        "CASE WHEN dc.object_id IS NULL THEN 0 ELSE 1 END "
        "FROM sys.columns c JOIN sys.types t ON c.user_type_id=t.user_type_id "
        "LEFT JOIN sys.default_constraints dc ON dc.parent_object_id=c.object_id AND dc.parent_column_id=c.column_id "
        f"WHERE c.object_id=OBJECT_ID(N'dbo.{table}') ORDER BY c.column_id"
    )
    return [{"name": r[0], "type": (r[1] or "").lower(), "nullable": r[2] in ("1", "True"),
             "identity": r[3] in ("1", "True"), "computed": r[4] in ("1", "True"),
             "has_default": r[5] in ("1", "True")} for r in conn.query(sql)]


def _literal(value: object, typ: str) -> str:
    if isinstance(value, bytes):
        return core._sql_bytes(value)
    if isinstance(value, str):
        return "'" + value.replace("'", "''") + "'"
    if typ in {"real", "float", "decimal", "numeric", "money", "smallmoney"}:
        return repr(float(value))
    return str(int(value))


def _insert_fixture(conn: core.Odbc, tables: dict[str, list[dict[str, object]]],
                    account: str, name: str, select: bytes, before: bytes,
                    inserted: set[str]) -> None:
    vals: dict[str, dict[str, object]] = {
        "Character": {
            "AccountID": account, "Name": name,
            "cLevel": struct.unpack_from("<H", before, 34)[0], "Class": before[36],
            "LevelUpPoint": struct.unpack_from("<i", before, 40)[0],
            "Experience": struct.unpack_from("<i", before, 44)[0],
            "Strength": struct.unpack_from("<i", before, 52)[0], "Dexterity": struct.unpack_from("<i", before, 56)[0],
            "Vitality": struct.unpack_from("<i", before, 60)[0], "Energy": struct.unpack_from("<i", before, 64)[0],
            "Leadership": struct.unpack_from("<i", before, 68)[0], "Money": struct.unpack_from("<i", before, 48)[0],
            "Life": struct.unpack_from("<f", before, 72)[0], "MaxLife": struct.unpack_from("<f", before, 76)[0],
            "Mana": struct.unpack_from("<f", before, 80)[0], "MaxMana": struct.unpack_from("<f", before, 84)[0],
            "BP": struct.unpack_from("<f", before, 88)[0], "MaxBP": struct.unpack_from("<f", before, 92)[0],
            "Shield": struct.unpack_from("<f", before, 96)[0], "MaxShield": struct.unpack_from("<f", before, 100)[0],
            "Inventory": before[104:6079], "MagicList": before[6079:6325],
            "MapNumber": struct.unpack_from("<H", before, 6326)[0], "MapPosX": before[6328], "MapPosY": before[6329], "MapDir": before[6330],
            "PkCount": struct.unpack_from("<i", before, 6332)[0], "PkLevel": struct.unpack_from("<i", before, 6336)[0],
            "PkTime": struct.unpack_from("<i", before, 6340)[0], "CtlCode": select[6356],
            "Quest": before[6344:6394], "FruitAddPoint": struct.unpack_from("<H", before, 6394)[0],
            "FruitSubPoint": struct.unpack_from("<H", before, 6396)[0], "EffectList": before[6398:7406],
            "ExtInventory": before[7406], "ExtWarehouse": before[7407],
            "RuudMoney": struct.unpack_from("<i", select, 7428)[0], "GiftNewbiesStatus": select[7448],
            "LastGateIndex": struct.unpack_from("<i", before, 9084)[0],
            "GiantMountType": before[9088], "GiantMountStatus": before[9089],
            "CharacterIndex": struct.unpack_from("<q", select, 9144)[0],
        },
        "AccountCharacter": {"Id": account, "ExtWarehouse": before[7407], "GameIDC": ""},
        "MasterSkillTree": {"Name": name, "MasterLevel": struct.unpack_from("<H", select, 48)[0]},
    }
    if any(x["name"] == "InventoryCoint" for x in tables["Character"]):
        vals["Character"]["InventoryCoint"] = before[7408:9081]
    required = {
        "Character": {"AccountID", "Name", "cLevel", "Class", "LevelUpPoint", "Experience", "Strength", "Dexterity", "Vitality", "Energy", "Leadership", "Money", "Life", "MaxLife", "Mana", "MaxMana", "BP", "MaxBP", "Shield", "MaxShield", "Inventory", "MagicList", "MapNumber", "MapPosX", "MapPosY", "MapDir", "PkCount", "PkLevel", "PkTime", "Quest", "FruitAddPoint", "FruitSubPoint", "EffectList", "ExtInventory", "LastGateIndex", "GiantMountType", "GiantMountStatus"},
        "AccountCharacter": {"Id", "ExtWarehouse", "GameIDC"}, "MasterSkillTree": {"Name", "MasterLevel"},
    }
    for table in ("Character", "AccountCharacter", "MasterSkillTree"):
        cols = tables[table]
        available = {str(c["name"]) for c in cols}
        missing = required[table] - available
        if missing:
            raise RuntimeError(f"schema missing {table} fields: {','.join(sorted(missing))}")
        mapped = vals[table]
        for c in cols:
            col = str(c["name"])
            if c["identity"] or c["computed"] or c["type"] in {"timestamp", "rowversion"} or col in mapped:
                continue
            if not c["nullable"] and not c["has_default"]:
                raise RuntimeError(f"schema requires additional value {table}.{col}; refusing insert")
        ins_cols, ins_values = [], []
        for c in cols:
            col = str(c["name"])
            if col not in mapped or c["identity"] or c["computed"] or c["type"] in {"timestamp", "rowversion"}:
                continue
            ins_cols.append("[" + col.replace("]", "]]" ) + "]")
            ins_values.append(_literal(mapped[col], str(c["type"])))
        sql = f"INSERT INTO dbo.[{table}] ({','.join(ins_cols)}) VALUES ({','.join(ins_values)})"
        conn.exec(sql)
        inserted.add(table)


def _delete_inserted(conn: core.Odbc, inserted: set[str], account: str, name: str) -> None:
    # Exact synthetic primary keys only; never broad-table cleanup.
    if "Character" in inserted:
        conn.exec(f"DELETE FROM dbo.[Character] WHERE AccountID='{account}' AND Name='{name}'")
    if "MasterSkillTree" in inserted:
        conn.exec(f"DELETE FROM dbo.MasterSkillTree WHERE Name='{name}'")
    if "AccountCharacter" in inserted:
        conn.exec(f"DELETE FROM dbo.AccountCharacter WHERE Id='{account}'")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--oracle-port", type=int, required=True)
    parser.add_argument("--native-pid", type=int, required=True, help="expected native DataServer PID owning this listener")
    parser.add_argument("--oracle-db", choices=("MuOnline",), default="MuOnline")
    parser.add_argument("--unique-fixture", action="store_true", required=True)
    parser.add_argument("--fixtures", type=Path, default=Path(".probe_cs/stage2_fixture"))
    parser.add_argument("--result-log", type=Path, help="optional safe JSON result path")
    args = parser.parse_args()
    if args.oracle_port == 55960 or not (1 <= args.oracle_port <= 65535) or args.native_pid == 12084:
        print(json.dumps({"status": "refused", "reason": "listener is excluded or invalid"}))
        return 2
    cred = core._read_ab_credentials()
    if cred["database"] != args.oracle_db:
        print(json.dumps({"status": "refused", "reason": "saved source database mismatch"}))
        return 2
    if not _native_listener(args.oracle_port, args.native_pid):
        print(json.dumps({"status": "refused", "reason": "port is not owned by the expected native DataServer PID"}))
        return 2

    guid = uuid.uuid4().hex.upper()
    account, name = "CX" + guid[:8], "CY" + guid[:8]
    select_seed, before, after = _remap_fixtures(args.fixtures, account, name)
    inserted: set[str] = set()
    result: dict[str, object] = {"status": "failed", "mode": "native original oracle", "database": args.oracle_db,
                                 "fixture_identity": [account, name], "native_port": args.oracle_port,
                                 "native_pid": args.native_pid, "cleanup": "pending"}
    exit_code = 1
    try:
        with core.Odbc(cred, args.oracle_db) as conn:
            if not _native_listener(args.oracle_port, args.native_pid):
                raise RuntimeError("native listener ownership changed")
            tables = {t: _columns(conn, t) for t in ("Character", "AccountCharacter", "MasterSkillTree")}
            for table, where in (("Character", f"AccountID='{account}' AND Name='{name}'"),
                                 ("AccountCharacter", f"Id='{account}'"),
                                 ("MasterSkillTree", f"Name='{name}'")):
                count = conn.query(f"SELECT COUNT(*) FROM dbo.[{table}] WHERE {where}")
                if not count or count[0][0] != "0":
                    raise RuntimeError("GUID-derived fixture key already exists; refusing write")
            _insert_fixture(conn, tables, account, name, select_seed, before, inserted)
            initial = core._row_state(conn, account, name)
            core._send(args.oracle_port, before[:-1], want_reply=False)
            time.sleep(0.35)
            short_after = core._row_state(conn, account, name)
            if initial != short_after:
                raise RuntimeError("9089-byte save changed database rows")
            core._send(args.oracle_port, after, want_reply=False)
            deadline = time.monotonic() + 8
            state = initial
            while time.monotonic() < deadline:
                state = core._row_state(conn, account, name)
                if state != initial:
                    break
                time.sleep(0.15)
            if state == initial:
                raise RuntimeError("complete 9090-byte save made no database change")
            save_errors = core._validate_saved_state(state, after)
            if save_errors:
                raise RuntimeError("0x30 database verification failed: " + ",".join(save_errors))
            reply = core._send(args.oracle_port, core._make_select_request(account, name), want_reply=True)
            if reply is None or len(reply) != core.SELECT_REPLY_LENGTH or reply[8] != 0x04 or reply[43] != 1:
                raise RuntimeError("0x04 did not return one successful 9152-byte reply")
            post_select = core._row_state(conn, account, name)
            errors = core._validate_select_reply(reply, after, post_select, name, select_seed)
            if errors:
                raise RuntimeError("0x04 reply verification failed: " + ",".join(errors))
            result.update(status="pass", save_verified=True, truncated_9089_unchanged=True,
                          select_reply_bytes=len(reply), select_verified=True,
                          inventory_bytes=5975, tail_verified=True,
                          inventory_coint_column=any(c["name"] == "InventoryCoint" for c in tables["Character"]))
            exit_code = 0
    except core.OdbcFailure as exc:
        result.update(status="failed", stage="SQL", sqlstate=exc.state, native_error=exc.native)
    except Exception as exc:
        result.update(status="failed", error_type=type(exc).__name__, error=str(exc))
    finally:
        try:
            if inserted:
                with core.Odbc(cred, args.oracle_db) as conn:
                    _delete_inserted(conn, inserted, account, name)
                    remaining = []
                    for table, where in (("Character", f"AccountID='{account}' AND Name='{name}'"),
                                         ("AccountCharacter", f"Id='{account}'"),
                                         ("MasterSkillTree", f"Name='{name}'")):
                        rows = conn.query(f"SELECT COUNT(*) FROM dbo.[{table}] WHERE {where}")
                        if rows and rows[0][0] != "0":
                            remaining.append(table)
                    if remaining:
                        raise RuntimeError("cleanup key remains in: " + ",".join(remaining))
            result["cleanup"] = "exact_fixture_keys_removed_and_verified"
        except Exception as exc:
            result["cleanup"] = "failed"
            result["cleanup_error_type"] = type(exc).__name__
            exit_code = 1
    payload = json.dumps(result, separators=(",", ":"))
    if args.result_log:
        args.result_log.parent.mkdir(parents=True, exist_ok=True)
        args.result_log.write_text(payload + "\n", encoding="utf-8")
    print(payload)
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
