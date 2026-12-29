#!/usr/bin/env python3
"""Isolated SQL acceptance for DataServer 0x30 save and 0x04 select.

Creates two GUID-guarded, schema-only databases, seeds one synthetic character in
each, then runs a private rewritten DataServer instance against each database.
The configured live MuOnline database and existing DataServer listener are never
written or reconfigured. Credentials are parsed in memory from the existing
ab_write_new.py SQLCMD assignment and are never printed or passed on a command
line. All test databases and temporary configs/process directories are removed
in finally blocks.

Optional --save-frame accepts a full 9090-byte 0x30 frame from a GS test vector;
otherwise a deterministic complete frame is generated locally. The harness is
single-side SQL validation until an original-oracle binary/config is supplied.
"""
from __future__ import annotations

import argparse
import ast
import ctypes
import ctypes.wintypes as wintypes
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import struct
import subprocess
import sys
import tempfile
import time
import uuid
import winreg


ROOT = Path(__file__).resolve().parents[2]
DS_ROOT = ROOT / "S21-DataServer"
SOURCE_CONFIG = DS_ROOT / "tools" / "ab_write_new.py"
RELEASE = DS_ROOT / "src" / "bin" / "Release" / "net8.0"
SAVE_LENGTH = 9090
SELECT_REPLY_LENGTH = 9152
PREFIX = "CodexSaveStage2_"

SQL_HANDLE_ENV = 1
SQL_HANDLE_DBC = 2
SQL_HANDLE_STMT = 3
SQL_ATTR_ODBC_VERSION = 200
SQL_OV_ODBC3 = 3
SQL_NTS = -3
SQL_DRIVER_NOPROMPT = 0
SQL_SUCCESS = 0
SQL_SUCCESS_WITH_INFO = 1
SQL_NO_DATA = 100
SQL_C_WCHAR = -8
SQL_C_SLONG = 4
SQL_C_SSHORT = 5
SQL_C_UTINYINT = -28


class OdbcFailure(RuntimeError):
    def __init__(self, operation: str, state: str = "", native: int = 0):
        super().__init__(operation)
        self.state = state
        self.native = native


def _read_ab_credentials() -> dict[str, str]:
    """Read only the saved SQLCMD fields; never log the parsed values."""
    tree = ast.parse(SOURCE_CONFIG.read_text(encoding="utf-8"))
    fields: list[str] | None = None
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign) and any(
            isinstance(t, ast.Name) and t.id == "SQLCMD" for t in node.targets
        ):
            candidate = ast.literal_eval(node.value)
            if isinstance(candidate, list) and candidate[:1] == ["sqlcmd"]:
                fields = candidate
                break
    if fields is None:
        raise RuntimeError("saved SQL identity unavailable")
    args = {fields[i]: fields[i + 1] for i in range(1, len(fields) - 1, 2)}
    required = ("-S", "-U", "-P", "-d")
    if any(not args.get(k) for k in required):
        raise RuntimeError("saved SQL identity incomplete")
    return {"server": args["-S"], "user": args["-U"], "password": args["-P"], "database": args["-d"]}


def _odbc_quote(value: str) -> str:
    return "{" + value.replace("}", "}}") + "}"


class Odbc:
    """Small Windows ODBC wrapper; connection secrets stay in this process."""

    def __init__(self, cred: dict[str, str], database: str, dsn: str | None = None):
        if os.name != "nt":
            raise RuntimeError("this harness currently requires Windows ODBC")
        self.api = ctypes.WinDLL("odbc32.dll")
        self._bind()
        self.env = ctypes.c_void_p()
        self.dbc = ctypes.c_void_p()
        self._check(self.api.SQLAllocHandle(SQL_HANDLE_ENV, None, ctypes.byref(self.env)), SQL_HANDLE_ENV, self.env, "alloc env")
        self._check(self.api.SQLSetEnvAttr(self.env, SQL_ATTR_ODBC_VERSION, ctypes.c_void_p(SQL_OV_ODBC3), 0), SQL_HANDLE_ENV, self.env, "set env")
        self._check(self.api.SQLAllocHandle(SQL_HANDLE_DBC, self.env, ctypes.byref(self.dbc)), SQL_HANDLE_ENV, self.env, "alloc connection")
        conn = (f"DSN={_odbc_quote(dsn)};" if dsn else
                "Driver={ODBC Driver 17 for SQL Server};"
                f"Server={_odbc_quote(cred['server'])};"
                f"Database={_odbc_quote(database)};"
                f"UID={_odbc_quote(cred['user'])};PWD={_odbc_quote(cred['password'])};"
                "Encrypt=no;TrustServerCertificate=yes;Connection Timeout=5;")
        out = ctypes.create_unicode_buffer(2048)
        out_len = ctypes.c_short()
        rc = self.api.SQLDriverConnectW(self.dbc, None, conn, SQL_NTS, out, len(out), ctypes.byref(out_len), SQL_DRIVER_NOPROMPT)
        if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO):
            self._raise(SQL_HANDLE_DBC, self.dbc, "connect")
        actual = self.query("SELECT DB_NAME()")
        if not actual or actual[0][0] != database:
            self.close()
            raise RuntimeError("connected database identity mismatch")

    def _bind(self) -> None:
        api = self.api
        api.SQLAllocHandle.argtypes = [ctypes.c_short, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
        api.SQLAllocHandle.restype = ctypes.c_short
        api.SQLSetEnvAttr.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_int]
        api.SQLSetEnvAttr.restype = ctypes.c_short
        api.SQLDriverConnectW.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wintypes.LPCWSTR, ctypes.c_short, wintypes.LPWSTR, ctypes.c_short, ctypes.POINTER(ctypes.c_short), ctypes.c_ushort]
        api.SQLDriverConnectW.restype = ctypes.c_short
        api.SQLDisconnect.argtypes = [ctypes.c_void_p]
        api.SQLDisconnect.restype = ctypes.c_short
        api.SQLFreeHandle.argtypes = [ctypes.c_short, ctypes.c_void_p]
        api.SQLFreeHandle.restype = ctypes.c_short
        api.SQLAllocStmt = api.SQLAllocHandle
        api.SQLExecDirectW.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR, ctypes.c_int]
        api.SQLExecDirectW.restype = ctypes.c_short
        api.SQLNumResultCols.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_short)]
        api.SQLNumResultCols.restype = ctypes.c_short
        api.SQLFetch.argtypes = [ctypes.c_void_p]
        api.SQLFetch.restype = ctypes.c_short
        api.SQLGetData.argtypes = [ctypes.c_void_p, ctypes.c_ushort, ctypes.c_short, ctypes.c_void_p, ctypes.c_ssize_t, ctypes.POINTER(ctypes.c_ssize_t)]
        api.SQLGetData.restype = ctypes.c_short
        api.SQLGetDiagRecW.argtypes = [ctypes.c_short, ctypes.c_void_p, ctypes.c_short, wintypes.LPWSTR, ctypes.POINTER(ctypes.c_int), wintypes.LPWSTR, ctypes.c_short, ctypes.POINTER(ctypes.c_short)]
        api.SQLGetDiagRecW.restype = ctypes.c_short

    def _diag(self, handle_type: int, handle: ctypes.c_void_p) -> tuple[str, int]:
        state = ctypes.create_unicode_buffer(6)
        native = ctypes.c_int()
        message = ctypes.create_unicode_buffer(2)
        msg_len = ctypes.c_short()
        rc = self.api.SQLGetDiagRecW(handle_type, handle, 1, state, ctypes.byref(native), message, len(message), ctypes.byref(msg_len))
        return (state.value if rc in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO) else "", native.value)

    def _raise(self, handle_type: int, handle: ctypes.c_void_p, operation: str) -> None:
        state, native = self._diag(handle_type, handle)
        raise OdbcFailure(operation, state, native)

    def _check(self, rc: int, handle_type: int, handle: ctypes.c_void_p, operation: str) -> None:
        if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO):
            self._raise(handle_type, handle, operation)

    def exec(self, sql: str) -> None:
        stmt = ctypes.c_void_p()
        self._check(self.api.SQLAllocHandle(SQL_HANDLE_STMT, self.dbc, ctypes.byref(stmt)), SQL_HANDLE_DBC, self.dbc, "alloc statement")
        try:
            rc = self.api.SQLExecDirectW(stmt, sql, SQL_NTS)
            if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO, SQL_NO_DATA):
                self._raise(SQL_HANDLE_STMT, stmt, "execute")
            self.api.SQLFreeHandle(SQL_HANDLE_STMT, stmt)
            stmt = ctypes.c_void_p()
            # Consume result sets from CREATE/ALTER/EXEC batch statements.
        finally:
            if stmt:
                self.api.SQLFreeHandle(SQL_HANDLE_STMT, stmt)

    def query(self, sql: str) -> list[list[str | None]]:
        stmt = ctypes.c_void_p()
        self._check(self.api.SQLAllocHandle(SQL_HANDLE_STMT, self.dbc, ctypes.byref(stmt)), SQL_HANDLE_DBC, self.dbc, "alloc statement")
        rows: list[list[str | None]] = []
        try:
            rc = self.api.SQLExecDirectW(stmt, sql, SQL_NTS)
            if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO, SQL_NO_DATA):
                self._raise(SQL_HANDLE_STMT, stmt, "query")
            count = ctypes.c_short()
            self._check(self.api.SQLNumResultCols(stmt, ctypes.byref(count)), SQL_HANDLE_STMT, stmt, "column count")
            while True:
                rc = self.api.SQLFetch(stmt)
                if rc == SQL_NO_DATA:
                    break
                if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO):
                    self._raise(SQL_HANDLE_STMT, stmt, "fetch")
                row: list[str | None] = []
                for col in range(1, count.value + 1):
                    buf = ctypes.create_unicode_buffer(8192)
                    ind = ctypes.c_ssize_t()
                    rc = self.api.SQLGetData(stmt, col, SQL_C_WCHAR, buf, ctypes.sizeof(buf), ctypes.byref(ind))
                    if rc not in (SQL_SUCCESS, SQL_SUCCESS_WITH_INFO):
                        self._raise(SQL_HANDLE_STMT, stmt, "read column")
                    row.append(None if ind.value == -1 else buf.value)
                rows.append(row)
            return rows
        finally:
            self.api.SQLFreeHandle(SQL_HANDLE_STMT, stmt)

    def close(self) -> None:
        if self.dbc:
            self.api.SQLDisconnect(self.dbc)
            self.api.SQLFreeHandle(SQL_HANDLE_DBC, self.dbc)
            self.dbc = ctypes.c_void_p()
        if self.env:
            self.api.SQLFreeHandle(SQL_HANDLE_ENV, self.env)
            self.env = ctypes.c_void_p()

    def __enter__(self) -> "Odbc":
        return self

    def __exit__(self, *_: object) -> None:
        self.close()


def _sql_ident(name: str) -> str:
    if not re.fullmatch(r"CodexSaveStage2_[0-9a-f]{32}_[AB]", name):
        raise RuntimeError("refusing database name outside this run's guard")
    return f"[{name}]"


def _fixed(value: str, length: int) -> bytes:
    raw = value.encode("ascii")
    if len(raw) > length:
        raise ValueError("fixture identity too long")
    return raw.ljust(length, b"\0")


def _frame(head: int, payload: bytes, sub: int = 0) -> bytes:
    total = 10 + len(payload)
    return bytes([0x38]) + struct.pack("<I", total) + bytes([0xF9, sub, 0, head, 0]) + payload


def _field(buf: bytearray, offset: int, value: bytes) -> None:
    buf[offset : offset + len(value)] = value


def _make_default_save(account: str, name: str) -> bytes:
    req = bytearray(SAVE_LENGTH)
    _field(req, 0, bytes([0x38]))
    struct.pack_into("<I", req, 1, SAVE_LENGTH)
    req[5:10] = bytes([0xF9, 0, 0, 0x30, 0])
    req[12:23] = _fixed(account, 11)
    req[23:34] = _fixed(name, 11)
    struct.pack_into("<H", req, 34, 321)
    req[36] = 7
    for off, val in ((40, 0x10203), (44, 0x20304), (48, 0x30405), (52, 0x40506), (56, 0x50607), (60, 0x60708), (64, 0x70809), (68, 0x8090A)):
        struct.pack_into("<i", req, off, val)
    for i, val in enumerate((123.25, 234.5, 56.75, 67.875, 78.125, 89.25, 90.5, 101.75)):
        struct.pack_into("<f", req, 72 + 4 * i, val)
    for start, length, seed in ((104, 5975, 13), (6079, 246, 31), (6344, 50, 47), (6398, 1008, 61), (7408, 1673, 79)):
        req[start : start + length] = bytes((i * 17 + seed) & 0xFF for i in range(length))
    struct.pack_into("<H", req, 6326, 321)
    req[6328:6331] = bytes([41, 42, 3])
    struct.pack_into("<iii", req, 6332, 11, 12, 13)
    struct.pack_into("<HH", req, 6394, 21, 22)
    req[7406:7408] = bytes([2, 3])
    struct.pack_into("<i", req, 9084, 0x12345678)
    req[9088:9090] = bytes([0xA5, 1])
    return bytes(req)


def _load_save_frame(path: Path | None, account: str, name: str) -> bytes:
    if path is None:
        frame = _make_default_save(account, name)
    else:
        frame = path.read_bytes()
    if len(frame) != SAVE_LENGTH or frame[0] != 0x38 or struct.unpack_from("<I", frame, 1)[0] != SAVE_LENGTH or frame[8] != 0x30:
        raise ValueError("save frame must be one complete 9090-byte 0x30 frame")
    return frame


def _decode_identity(raw: bytes) -> str:
    value = raw.split(b"\0", 1)[0].decode("ascii")
    if not value or not re.fullmatch(r"[A-Za-z0-9_]{1,11}", value):
        raise ValueError("save frame identity must be ASCII alphanumeric/underscore")
    return value


def _sql_bytes(data: bytes) -> str:
    return "0x" + data.hex()


def _safe_log_tail(path: Path, cred: dict[str, str]) -> str:
    try:
        lines = path.read_text(encoding="utf-8", errors="replace").splitlines()[-12:]
    except OSError:
        return ""
    out = " | ".join(lines)
    for secret in (cred.get("password", ""), cred.get("user", "")):
        if secret:
            out = out.replace(secret, "<redacted>")
    return out[:2500]


def _select_seed_from_save(save: bytes) -> bytes:
    """Construct the minimal pre-save 0x04 view for the deterministic fallback."""
    out = bytearray(SELECT_REPLY_LENGTH)
    out[0] = 0x38
    struct.pack_into("<I", out, 1, SELECT_REPLY_LENGTH)
    out[5:10] = bytes([0xF9, 0, 0, 0x04, 0])
    out[12:23] = save[12:23]
    out[32:43] = save[23:34]
    out[43] = 1
    out[44] = save[36]
    out[46:48] = save[34:36]
    struct.pack_into("<H", out, 48, 99)
    for dest, src, size in ((52, 40, 4), (56, 44, 4), (60, 48, 4), (64, 52, 4), (68, 56, 4), (72, 60, 4), (76, 64, 4), (80, 68, 4), (116, 104, 5975), (6091, 6079, 246), (6357, 6344, 50), (6412, 6398, 1008)):
        out[dest : dest + size] = save[src : src + size]
    # 0x04 select serializes life/mana/shield stats as int32; 0x30 save
    # carries the corresponding values as float32.
    for i in range(8):
        struct.pack_into("<i", out, 84 + 4 * i, int(struct.unpack_from("<f", save, 72 + 4 * i)[0]))
    out[6338:6340] = save[6326:6328]
    out[6340:6343] = save[6328:6331]
    out[6344:6356] = save[6332:6344]
    out[6408:6412] = save[6394:6398]
    out[7420] = save[7406]
    out[7421] = save[7407]
    for offset, val in ((7432, 41), (7436, 42), (7440, 43)):
        struct.pack_into("<i", out, offset, val)
    out[7448] = 4
    struct.pack_into("<i", out, 7428, 28)
    struct.pack_into("<i", out, 9132, struct.unpack_from("<i", save, 9084)[0])
    out[9136:9138] = save[9088:9090]
    struct.pack_into("<q", out, 9144, 987654321)
    return bytes(out)


def _validate_before_pair(select_before: bytes, save_before: bytes) -> None:
    """Require all fields represented in both captures to agree before mutation."""
    pairs = ((44, 36, 1), (46, 34, 2), (52, 40, 4), (56, 44, 4), (60, 48, 4),
             (64, 52, 4), (68, 56, 4), (72, 60, 4), (76, 64, 4), (80, 68, 4),
             (84, 72, 32), (116, 104, 5975), (6091, 6079, 246), (6338, 6326, 2),
             (6340, 6328, 3), (6344, 6332, 12), (6357, 6344, 50), (6408, 6394, 4),
             (6412, 6398, 1008), (7420, 7406, 1), (9132, 9084, 4), (9136, 9088, 2))
    for reply_off, save_off, size in pairs:
        left, right = select_before[reply_off : reply_off + size], save_before[save_off : save_off + size]
        if reply_off == 84:
            # 0x04 reply stores these eight stat values as signed integers;
            # 0x30 request stores the same values as IEEE single precision.
            equal = all(struct.unpack_from("<i", left, i * 4)[0] == int(struct.unpack_from("<f", right, i * 4)[0]) for i in range(8))
        else:
            equal = left == right
        if not equal:
            raise ValueError(f"select-before/save-before mismatch at reply offset {reply_off}")
    if select_before[12:23] != save_before[12:23] or select_before[32:43] != save_before[23:34]:
        raise ValueError("fixture identities do not match")


def _load_fixtures(directory: Path) -> tuple[bytes, bytes, bytes]:
    select_before = (directory / "select-before.bin").read_bytes()
    save_before = (directory / "save-before.bin").read_bytes()
    save_after = (directory / "save-after.bin").read_bytes()
    if len(select_before) != SELECT_REPLY_LENGTH or select_before[0] != 0x38 or struct.unpack_from("<I", select_before, 1)[0] != SELECT_REPLY_LENGTH or select_before[8] != 0x04 or select_before[43] != 1:
        raise ValueError("select-before must be one complete successful 9152-byte 0x04 reply")
    for label, frame in (("save-before", save_before), ("save-after", save_after)):
        if len(frame) != SAVE_LENGTH or frame[0] != 0x38 or struct.unpack_from("<I", frame, 1)[0] != SAVE_LENGTH or frame[8] != 0x30:
            raise ValueError(f"{label} must be one complete 9090-byte 0x30 frame")
    _validate_before_pair(select_before, save_before)
    if save_before[12:23] != save_after[12:23] or save_before[23:34] != save_after[23:34]:
        raise ValueError("save-before/save-after identities differ")
    return select_before, save_before, save_after


def _create_schema(conn: Odbc, account: str, name: str, select_seed: bytes, before_save: bytes) -> None:
    # Minimal schema-only clone: no rows from MuOnline are copied. InventoryCoint
    # is intentionally absent to exercise the original feature-45 column gate.
    conn.exec("""
CREATE TABLE dbo.[Character](
 AccountID varchar(11) NOT NULL, Name varchar(11) NOT NULL,
 cLevel int NOT NULL, Class tinyint NOT NULL, LevelUpPoint int NOT NULL, Experience int NOT NULL,
 Strength int NOT NULL, Dexterity int NOT NULL, Vitality int NOT NULL, Energy int NOT NULL, Leadership int NOT NULL,
 Money int NOT NULL, Life real NOT NULL, MaxLife real NOT NULL, Mana real NOT NULL, MaxMana real NOT NULL,
 BP real NOT NULL, MaxBP real NOT NULL, Shield real NOT NULL, MaxShield real NOT NULL,
 Inventory varbinary(5975) NOT NULL, MagicList varbinary(246) NOT NULL,
 MapNumber int NOT NULL, MapPosX tinyint NOT NULL, MapPosY tinyint NOT NULL, MapDir tinyint NOT NULL,
 PkCount int NOT NULL, PkLevel int NOT NULL, PkTime int NOT NULL, CtlCode tinyint NOT NULL,
 Quest varbinary(50) NOT NULL, FruitAddPoint int NOT NULL, FruitSubPoint int NOT NULL,
 EffectList varbinary(1008) NOT NULL, ExtInventory tinyint NOT NULL,
 RuudMoney int NOT NULL, GiftNewbiesStatus tinyint NOT NULL, LastGateIndex int NOT NULL,
 GiantMountType tinyint NOT NULL, GiantMountStatus tinyint NOT NULL, CharacterIndex bigint NOT NULL,
 CONSTRAINT PK_CodexCharacter PRIMARY KEY(AccountID,Name));
CREATE TABLE dbo.AccountCharacter(
 Id varchar(11) NOT NULL PRIMARY KEY, ExtWarehouse tinyint NOT NULL, GameIDC varchar(11) NULL);
CREATE TABLE dbo.MasterSkillTree(Name varchar(11) NOT NULL PRIMARY KEY, MasterLevel int NOT NULL);
""")
    # SQL Server requires CREATE PROCEDURE to be first in its batch.
    reset_values = [struct.unpack_from("<i", select_seed, o)[0] for o in (7432, 7436, 7440)]
    for proc, value in zip(("WZ_GetResetInfo", "WZ_GetMasterResetInfo", "WZ_GetEnhanceResetInfo"), reset_values):
        conn.exec(f"CREATE PROCEDURE dbo.{proc} @a varchar(11), @n varchar(11) AS BEGIN SET NOCOUNT ON; SELECT CONVERT(int,{value}); END;")
    # Seed only the synthetic baseline represented by the provided pre-save
    # vector; no rows are read or copied from the live MuOnline database.
    def i16(off: int) -> int: return struct.unpack_from("<H", before_save, off)[0]
    def i32(off: int) -> int: return struct.unpack_from("<i", before_save, off)[0]
    def f32(off: int) -> str: return repr(struct.unpack_from("<f", before_save, off)[0])
    def u8(off: int) -> int: return before_save[off]
    old_inventory = before_save[104:6079]
    old_magic = before_save[6079:6325]
    old_quest = before_save[6344:6394]
    old_effect = before_save[6398:7406]
    cols = "AccountID,Name,cLevel,Class,LevelUpPoint,Experience,Strength,Dexterity,Vitality,Energy,Leadership,Money,Life,MaxLife,Mana,MaxMana,BP,MaxBP,Shield,MaxShield,Inventory,MagicList,MapNumber,MapPosX,MapPosY,MapDir,PkCount,PkLevel,PkTime,CtlCode,Quest,FruitAddPoint,FruitSubPoint,EffectList,ExtInventory,RuudMoney,GiftNewbiesStatus,LastGateIndex,GiantMountType,GiantMountStatus,CharacterIndex"
    vals = (
        f"'{account}','{name}',{i16(34)},{u8(36)},{i32(40)},{i32(44)},{i32(52)},{i32(56)},{i32(60)},{i32(64)},{i32(68)},{i32(48)},"
        f"{f32(72)},{f32(76)},{f32(80)},{f32(84)},{f32(88)},{f32(92)},{f32(96)},{f32(100)},"
        f"{_sql_bytes(old_inventory)},{_sql_bytes(old_magic)},{i16(6326)},{u8(6328)},{u8(6329)},{u8(6330)},"
        f"{i32(6332)},{i32(6336)},{i32(6340)},{select_seed[6356]},"
        f"{_sql_bytes(old_quest)},{i16(6394)},{i16(6396)},{_sql_bytes(old_effect)},{u8(7406)},"
        f"{struct.unpack_from('<i', select_seed, 7428)[0]},{select_seed[7448]},"
        f"{struct.unpack_from('<i', select_seed, 9132)[0]},{select_seed[9136]},{select_seed[9137]},"
        f"{struct.unpack_from('<q', select_seed, 9144)[0]}"
    )
    conn.exec(f"INSERT INTO dbo.[Character]({cols}) VALUES ({vals});")
    conn.exec(f"INSERT INTO dbo.AccountCharacter(Id,ExtWarehouse,GameIDC) VALUES ('{account}',{select_seed[7421]},'OLDCHAR');")
    conn.exec(f"INSERT INTO dbo.MasterSkillTree(Name,MasterLevel) VALUES ('{name}',{struct.unpack_from('<H',select_seed,48)[0]});")


def _row_state(conn: Odbc, account: str, name: str) -> list[str | None]:
    q = (
        "SELECT cLevel,Class,LevelUpPoint,Experience,Strength,Dexterity,Vitality,Energy,Leadership,Money,"
        "CONVERT(varchar(8),CONVERT(binary(4),Life),2),CONVERT(varchar(8),CONVERT(binary(4),MaxLife),2),"
        "CONVERT(varchar(8),CONVERT(binary(4),Mana),2),CONVERT(varchar(8),CONVERT(binary(4),MaxMana),2),"
        "CONVERT(varchar(8),CONVERT(binary(4),BP),2),CONVERT(varchar(8),CONVERT(binary(4),MaxBP),2),"
        "CONVERT(varchar(8),CONVERT(binary(4),Shield),2),CONVERT(varchar(8),CONVERT(binary(4),MaxShield),2),"
        "MapNumber,MapPosX,MapPosY,MapDir,PkCount,PkLevel,PkTime,"
        "CONVERT(varchar(64),HASHBYTES('SHA2_256',Inventory),2),DATALENGTH(Inventory),"
        "CONVERT(varchar(64),HASHBYTES('SHA2_256',MagicList),2),DATALENGTH(MagicList),"
        "CONVERT(varchar(64),HASHBYTES('SHA2_256',Quest),2),DATALENGTH(Quest),"
        "CONVERT(varchar(64),HASHBYTES('SHA2_256',EffectList),2),DATALENGTH(EffectList),"
        "FruitAddPoint,FruitSubPoint,ExtInventory,LastGateIndex,GiantMountType,GiantMountStatus "
        f"FROM dbo.[Character] WHERE AccountID='{account}' AND Name='{name}'"
    )
    rows = conn.query(q)
    if len(rows) != 1:
        raise RuntimeError("synthetic character row missing or duplicated")
    account_rows = conn.query(f"SELECT ExtWarehouse,COALESCE(GameIDC,'') FROM dbo.AccountCharacter WHERE Id='{account}'")
    if len(account_rows) != 1:
        raise RuntimeError("synthetic account row missing or duplicated")
    return rows[0] + account_rows[0]


def _validate_saved_state(state: list[str | None], frame: bytes) -> list[str]:
    errors: list[str] = []
    scalar_offsets = [34, 36, 40, 44, 52, 56, 60, 64, 68, 48]
    state_indices = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
    for off, idx, fmt in zip(scalar_offsets, state_indices, ("<H", "<B", "<i", "<i", "<i", "<i", "<i", "<i", "<i", "<i")):
        got = int(state[idx] or "0")
        want = struct.unpack_from(fmt, frame, off)[0]
        if got != want:
            errors.append(f"scalar@{off}")
    for frame_off, state_idx, size in ((72, 10, 4), (76, 11, 4), (80, 12, 4), (84, 13, 4), (88, 14, 4), (92, 15, 4), (96, 16, 4), (100, 17, 4)):
        if (state[state_idx] or "").upper() != frame[frame_off : frame_off + size][::-1].hex().upper():
            errors.append(f"float@{frame_off}")
    expected_blobs = ((104, 25, 5975), (6079, 27, 246), (6344, 29, 50), (6398, 31, 1008))
    for off, hash_idx, size in expected_blobs:
        expected = hashlib.sha256(frame[off : off + size]).hexdigest().upper()
        if (state[hash_idx] or "").upper() != expected or int(state[hash_idx + 1] or "-1") != size:
            errors.append(f"blob@{off}")
    expected_scalars = ((6326, 18, "<H"), (6328, 19, "<B"), (6329, 20, "<B"), (6330, 21, "<B"),
                        (6332, 22, "<i"), (6336, 23, "<i"), (6340, 24, "<i"), (6394, 33, "<H"),
                        (6396, 34, "<H"), (7406, 35, "<B"), (9084, 36, "<i"), (9088, 37, "<B"), (9089, 38, "<B"))
    for off, idx, fmt in expected_scalars:
        if int(state[idx] or "0") != struct.unpack_from(fmt, frame, off)[0]:
            errors.append(f"scalar@{off}")
    if int(state[39] or "0") != frame[7407]:
        errors.append("AccountCharacter.ExtWarehouse")
    return errors


def _make_select_request(account: str, name: str) -> bytes:
    p = bytearray(43)
    p[0:1] = b"\x38"
    struct.pack_into("<I", p, 1, len(p))
    p[5:10] = bytes([0xF9, 0, 0, 0x04, 0])
    p[12:23] = _fixed(account, 11)
    p[32:43] = _fixed(name, 11)
    return bytes(p)


def _receive_frame(sock: socket.socket) -> bytes:
    head = bytearray()
    while len(head) < 5:
        part = sock.recv(5 - len(head))
        if not part:
            raise RuntimeError("connection closed before reply header")
        head.extend(part)
    if head[0] != 0x38:
        raise RuntimeError("unexpected reply frame marker")
    size = struct.unpack_from("<I", head, 1)[0]
    if size < 10 or size > 100_000:
        raise RuntimeError("invalid reply size")
    out = bytearray(head)
    while len(out) < size:
        part = sock.recv(size - len(out))
        if not part:
            raise RuntimeError("truncated reply frame")
        out.extend(part)
    return bytes(out)


def _send(port: int, frame: bytes, want_reply: bool = False) -> bytes | None:
    with socket.create_connection(("127.0.0.1", port), timeout=3) as sock:
        sock.settimeout(5)
        sock.sendall(frame)
        if want_reply:
            return _receive_frame(sock)
        time.sleep(0.35)
        return None


def _free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return int(s.getsockname()[1])


def _register_private_dsn(name: str, database: str, cred: dict[str, str]) -> None:
    base = r"Software\ODBC\ODBC.INI"
    with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, base + r"\ODBC Data Sources", 0, winreg.KEY_SET_VALUE) as key:
        winreg.SetValueEx(key, name, 0, winreg.REG_SZ, "ODBC Driver 17 for SQL Server")
    with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, base + "\\" + name, 0, winreg.KEY_SET_VALUE) as key:
        for field, value in (("Driver", r"C:\Windows\System32\msodbcsql17.dll"), ("Server", cred["server"]), ("Database", database), ("Trusted_Connection", "No")):
            winreg.SetValueEx(key, field, 0, winreg.REG_SZ, value)


def _remove_private_dsn(name: str) -> None:
    base = r"Software\ODBC\ODBC.INI"
    try:
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, base + "\\" + name)
    except FileNotFoundError:
        pass
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, base + r"\ODBC Data Sources", 0, winreg.KEY_SET_VALUE) as key:
            winreg.DeleteValue(key, name)
    except FileNotFoundError:
        pass


def _prepare_runtime(run_dir: Path, database: str, dsn: str, port: int, cred: dict[str, str]) -> Path:
    run_dir.mkdir(parents=True, exist_ok=False)
    for p in RELEASE.iterdir():
        if p.is_file() and p.name.lower() != "dataserver.ini":
            shutil.copy2(p, run_dir / p.name)
        elif p.is_dir() and p.name.lower() not in {"log", "packet_log", "runtime"}:
            shutil.copytree(p, run_dir / p.name)
    config = run_dir / "DataServer.ini"
    # This credential-bearing temporary config is under the OS temp directory,
    # never in the repository, and is removed with run_dir after the process exits.
    config.write_text(
        "[DataServerInfo]\n"
        f"DataServerPort = {port}\n"
        f"DataServerODBC = {dsn}\n"
        "EnableSymbolsOnName = true\n"
        "UseControlIP = false\n"
        "CaptureOnly = false\n"
        f"DbServer = {cred['server']}\n"
        f"DbDatabase = {database}\n"
        f"DbUser = {cred['user']}\n"
        f"DbPassword = {cred['password']}\n",
        encoding="ascii",
    )
    return config


def _run_rewriter(db: str, frame: bytes, cred: dict[str, str], run_root: Path, select_seed: bytes) -> dict[str, object]:
    ident_account = _decode_identity(frame[12:23])
    ident_name = _decode_identity(frame[23:34])
    port = _free_port()
    run_dir = run_root / (db[-1])
    # ODBC Data Source names are limited to 32 characters; keep this temporary
    # current-user DSN short while retaining a collision-resistant GUID suffix.
    dsn = "CS2" + db[len(PREFIX):len(PREFIX) + 8] + "_" + db[-1]
    _register_private_dsn(dsn, db, cred)
    proc: subprocess.Popen[bytes] | None = None
    log_file = None
    try:
        config = _prepare_runtime(run_dir, db, dsn, port, cred)
        log_path = run_dir / "stage2-process.log"
        log_file = log_path.open("wb")
        proc = subprocess.Popen(
            ["dotnet", "DataServer.Rewrite.dll", "--config", str(config), "--port", str(port), "--capture-only", "0"],
            cwd=run_dir,
            stdin=subprocess.DEVNULL,
            stdout=log_file,
            stderr=subprocess.STDOUT,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            if proc.poll() is not None:
                raise RuntimeError("private rewritten DS exited during startup")
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=0.25):
                    break
            except OSError:
                time.sleep(0.1)
        else:
            raise RuntimeError("private rewritten DS did not bind")

        # First prove the 9089-byte partial frame leaves the entire row unchanged.
        with Odbc(cred, db) as conn:
            before = _row_state(conn, ident_account, ident_name)
        _send(port, frame[:-1], want_reply=False)
        time.sleep(0.25)
        with Odbc(cred, db) as conn:
            after_short = _row_state(conn, ident_account, ident_name)
        if before != after_short:
            raise RuntimeError("9089-byte save changed synthetic row")

        _send(port, frame, want_reply=False)
        deadline = time.monotonic() + 8
        state: list[str | None] | None = None
        while time.monotonic() < deadline:
            with Odbc(cred, db) as conn:
                state = _row_state(conn, ident_account, ident_name)
            if state != before:
                break
            time.sleep(0.15)
        if state is None or state == before:
            raise RuntimeError("complete save did not change synthetic row; log=" + _safe_log_tail(log_path, cred))
        save_errors = _validate_saved_state(state, frame)
        if save_errors:
            raise RuntimeError("save SQL verification failed: " + ",".join(save_errors))

        select = _make_select_request(ident_account, ident_name)
        reply = _send(port, select, want_reply=True)
        if reply is None or len(reply) != SELECT_REPLY_LENGTH or reply[8] != 0x04 or reply[43] != 1:
            raise RuntimeError("0x04 select did not return one 9152-byte character reply")
        # Read after the select too: it intentionally updates GameIDC on the
        # synthetic AccountCharacter row; this must stay inside the test database.
        with Odbc(cred, db) as conn:
            post_select = _row_state(conn, ident_account, ident_name)
        select_errors = _validate_select_reply(reply, frame, post_select, ident_name, select_seed)
        if select_errors:
            raise RuntimeError("0x04 reply verification failed: " + ",".join(select_errors))
        return {
            "database": db,
            "port": port,
            "save_verified": True,
            "truncated_9089_unchanged": True,
            "select_reply_bytes": len(reply),
            "select_verified": True,
            "inventory_bytes": 5975,
            "tail_verified": True,
            "inventory_coint_column": False,
        }
    finally:
        if proc is not None and proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                # This PID is the process spawned by this harness, never the
                # existing listener. Do not kill by image name or port.
                proc.kill()
                proc.wait(timeout=3)
        if log_file is not None:
            log_file.close()
        _remove_private_dsn(dsn)


def _validate_select_reply(reply: bytes, frame: bytes, post_state: list[str | None], name: str, select_seed: bytes) -> list[str]:
    errors: list[str] = []
    if reply[44] != frame[36] or struct.unpack_from("<H", reply, 46)[0] != struct.unpack_from("<H", frame, 34)[0]:
        errors.append("class/level")
    offsets = ((52, 40, 4), (56, 44, 4), (60, 48, 4), (64, 52, 4), (68, 56, 4), (72, 60, 4), (76, 64, 4), (80, 68, 4))
    for out_off, in_off, size in offsets:
        if reply[out_off : out_off + size] != frame[in_off : in_off + size]:
            errors.append(f"reply@{out_off}")
    # The source handler writes this block as int32, while 0x30 carries f32.
    if any(struct.unpack_from("<i", reply, 84 + i * 4)[0] != int(struct.unpack_from("<f", frame, 72 + i * 4)[0]) for i in range(8)):
        errors.append("float-fields")
    for out_off, in_off, size, label in ((116, 104, 5975, "Inventory"), (6091, 6079, 246, "MagicList"), (6357, 6344, 50, "Quest"), (6412, 6398, 1008, "EffectList")):
        if reply[out_off : out_off + size] != frame[in_off : in_off + size]:
            errors.append(label)
    if struct.unpack_from("<H", reply, 6338)[0] != struct.unpack_from("<H", frame, 6326)[0] or reply[6340:6343] != frame[6328:6331]:
        errors.append("map")
    if reply[6344:6356] != frame[6332:6344]:
        errors.append("pk-fields")
    if struct.unpack_from("<H", reply, 6408)[0] != struct.unpack_from("<H", frame, 6394)[0] or struct.unpack_from("<H", reply, 6410)[0] != struct.unpack_from("<H", frame, 6396)[0]:
        errors.append("fruit-points")
    if reply[7420] != frame[7406] or reply[7421] != frame[7407]:
        errors.append("inventory/warehouse-expansion")
    if [struct.unpack_from("<i", reply, o)[0] for o in (7432, 7436, 7440)] != [41, 42, 43]:
        if reply[7432:7444] != select_seed[7432:7444]:
            errors.append("reset-procedures")
    if struct.unpack_from("<H", reply, 48)[0] != struct.unpack_from("<H", select_seed, 48)[0]:
        errors.append("MasterLevel")
    if reply[6356] != select_seed[6356] or reply[7428:7432] != select_seed[7428:7432] or reply[7448] != select_seed[7448]:
        errors.append("select auxiliary columns")
    # Native sub_1400210D0 normalizes GiantMountStatus after atoi:
    # v204 = v110 != 0 (ds_pseudo/shard_000.json lines 918-929).
    # The prior exact-byte assertion was a false positive: SQL keeps the raw
    # save byte, but 0x04 intentionally replies with 0/1.
    expected_mount = bytes((frame[9088], 1 if frame[9089] != 0 else 0))
    if struct.unpack_from("<i", reply, 9132)[0] != struct.unpack_from("<i", frame, 9084)[0] or reply[9136:9138] != expected_mount:
        errors.append("tail-fields(" + str(struct.unpack_from("<i", reply, 9132)[0]) + "," + reply[9136:9138].hex() + ")")
    if struct.unpack_from("<q", reply, 9144)[0] != struct.unpack_from("<q", select_seed, 9144)[0]:
        errors.append("CharacterIndex")
    if post_state[40] != name:
        errors.append("AccountCharacter.GameIDC write")
    return errors


def _drop_database(cred: dict[str, str], db: str) -> None:
    ident = _sql_ident(db)
    with Odbc(cred, "master") as conn:
        exists = conn.query(f"SELECT DB_ID(N'{db}')")
        if not exists or exists[0][0] in (None, ""):
            return
        conn.exec(f"ALTER DATABASE {ident} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;")
        conn.exec(f"DROP DATABASE {ident};")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--save-frame", type=Path, help="optional full 9090-byte GS 0x30 request frame")
    parser.add_argument("--fixtures", type=Path, help="directory containing select-before.bin, save-before.bin, save-after.bin")
    parser.add_argument("--keep-databases", action="store_true", help="not supported; test databases are always dropped")
    args = parser.parse_args()
    if args.keep_databases:
        print("refused: database retention is disabled")
        return 2

    if not RELEASE.joinpath("DataServer.Rewrite.dll").is_file():
        print("preflight_failed: rewritten DataServer Release build missing")
        return 2
    cred: dict[str, str] | None = None
    created: list[str] = []
    exit_code = 0
    stage = "initialize"
    success_summary: dict[str, object] | None = None
    cleanup_failed = False
    guid = uuid.uuid4().hex
    names = [f"{PREFIX}{guid}_A", f"{PREFIX}{guid}_B"]
    run_root = Path(tempfile.mkdtemp(prefix="codex-save-stage2-"))
    try:
        if args.fixtures and args.save_frame:
            raise ValueError("choose --fixtures or --save-frame")
        cred = _read_ab_credentials()
        if cred["database"] != "MuOnline":
            raise RuntimeError("unexpected saved database target")
        stage = "fixture load"
        if args.fixtures:
            select_seed, before_save, save = _load_fixtures(args.fixtures)
            source_account = _decode_identity(save[12:23])
            source_name = _decode_identity(save[23:34])
            account = "CX" + guid[:8].upper()
            name = "CY" + guid[:8].upper()
            select_seed, before_save, save = (bytearray(x) for x in (select_seed, before_save, save))
            for packet in (select_seed, before_save, save):
                packet[12:23] = _fixed(account, 11)
                if packet is select_seed:
                    packet[32:43] = _fixed(name, 11)
                else:
                    packet[23:34] = _fixed(name, 11)
            select_seed, before_save, save = bytes(select_seed), bytes(before_save), bytes(save)
        else:
            account = "CS" + guid[:8].upper()  # 10 ASCII bytes, consistent with fixture mode
            name = "CY" + guid[:8].upper()     # 10 ASCII bytes
            after_save = _load_save_frame(args.save_frame, account, name)
            before_mut = bytearray(after_save)
            struct.pack_into("<i", before_mut, 48, 10)
            struct.pack_into("<i", before_mut, 52, 5)
            before_mut[104:6079] = bytes([0xA5]) * 5975
            before_save = bytes(before_mut)
            save = after_save
            select_seed = _select_seed_from_save(before_save)
        stage = "fixture validation"
        _validate_before_pair(select_seed, before_save)
        if args.fixtures:
            # Supplied GS fixture currently asserts these independently derived values.
            expected = (save[36], struct.unpack_from("<i", save, 52)[0], struct.unpack_from("<i", save, 48)[0], struct.unpack_from("<H", save, 6326)[0], save[6328], save[6329], save[6330], save[9088], save[9089])
            if expected != (0x10, 101, 0x12345678, 3, 11, 17, 5, select_seed[9136], select_seed[9137]):
                raise ValueError("save-after does not match the supplied GS acceptance expectations")
        frame_account = _decode_identity(save[12:23])
        frame_name = _decode_identity(save[23:34])
        if account != frame_account or name != frame_name:
            raise ValueError("save frame identity mismatch")
        stage = "SQL permission check"
        with Odbc(cred, "master") as conn:
            info = conn.query("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')), HAS_PERMS_BY_NAME(NULL,NULL,'CREATE ANY DATABASE')")
            if not info or info[0][1] not in ("1", "True"):
                raise RuntimeError("saved identity lacks CREATE DATABASE permission")
            server = info[0][0]
            stage = "create isolated databases"
            for db in names:
                _sql_ident(db)
                exists = conn.query(f"SELECT DB_ID(N'{db}')")
                if exists and exists[0][0] not in (None, ""):
                    raise RuntimeError("GUID database collision; refusing to reuse existing database")
                conn.exec(f"CREATE DATABASE [{db}];")
                created.append(db)
        results = []
        for db in names:
            stage = f"schema and synthetic fixture {db[-1]}"
            with Odbc(cred, db) as conn:
                _create_schema(conn, account, name, select_seed, before_save)
            stage = f"rewrite SQL acceptance {db[-1]}"
            results.append(_run_rewriter(db, save, cred, run_root, select_seed))
        success_summary = {"status": "pass", "mode": "single-side rewritten SQL acceptance", "server": server, "source_database": cred["database"], "fixture_source": {"account": source_account, "character": source_name} if args.fixtures else "generated", "fixture_identity_remapped": [account, name], "test_databases": names, "results": results}
    except OdbcFailure as exc:
        exit_code = 1
        print(json.dumps({"status": "failed", "stage": stage, "sqlstate": exc.state, "native_error": exc.native}, separators=(",", ":")))
    except Exception as exc:
        exit_code = 1
        print(json.dumps({"status": "failed", "stage": stage, "error_type": type(exc).__name__, "error": str(exc)}, separators=(",", ":")))
    finally:
        if cred is not None:
            for db in reversed(created):
                try:
                    _drop_database(cred, db)
                except OdbcFailure as exc:
                    print(json.dumps({"cleanup": "failed", "database": db, "sqlstate": exc.state, "native_error": exc.native}, separators=(",", ":")))
                    exit_code = 1
                    cleanup_failed = True
                except Exception as exc:
                    print(json.dumps({"cleanup": "failed", "database": db, "error_type": type(exc).__name__}, separators=(",", ":")))
                    exit_code = 1
                    cleanup_failed = True
        shutil.rmtree(run_root, ignore_errors=True)
    if success_summary is not None:
        success_summary["cleanup"] = "failed" if cleanup_failed else "dropped"
        if cleanup_failed:
            success_summary["status"] = "failed"
            success_summary["stage"] = "cleanup"
        print(json.dumps(success_summary, separators=(",", ":")))
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
