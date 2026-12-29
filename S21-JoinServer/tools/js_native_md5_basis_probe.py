#!/usr/bin/env python3
"""Decide, on the live pair, which value head 0x01 compares the password against.

recovered.c splits by mode and the two halves look interchangeable until you
measure them:

  * plaintext branch (C:7795-7797) -- compares the frame window against the
    session record's +0x48 password copy, which head 0x40 filled from
    memb__pwd (C:9226-9234); it never re-reads the column;
  * MD5 branch (C:7837-7902) -- issues its own
    "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id='<account>'" inside the
    branch, decodes the column as hex nibbles into 16 bytes (buffer zeroed
    first, decode stops at NUL, FUN_140001550 then compares all 16 bytes) and
    a missing row goes straight to status 2 (C:7908-7912).

Discriminator: let head 0x40 build the record while the row is present, then
HIDE the row (rename memb___id -- reversible, unlike DELETE) and send head 0x01
with the password the record carries:

    MD5Encryption=0  ->  [46]=3   (record copy, duplicate branch)
    MD5Encryption=1  ->  [46]=2   (fresh column read; the copy was not used)

Measured 2026-11-05 on the isolated native (55975) and this repository's
rewrite (55985) against the same scratch DB: native and rewrite agree in both
modes. Before the fix the rewrite answered 1/0 in MD5 mode because it reused
the plaintext basis, letting a session snapshot vouch for a password the
database no longer holds.

Writes MEMB_INFO/MEMB_STAT, so aim it only at a scratch database -- never at
the delivery MuOnline. Harness prerequisites (see the manual's A/B section):
the native ini must be BOM-free and carry NewLicenseServer=1, and
MD5Encryption must be set to the mode under test in BOTH inis before starting.

    python S21-JoinServer/tools/js_native_md5_basis_probe.py --label plaintext-ctrl
    python S21-JoinServer/tools/js_native_md5_basis_probe.py --label md5
"""
from __future__ import annotations

import argparse
import os
import socket
import subprocess
import sys
import time

sys.path.insert(0, os.path.join("S21-JoinServer", "tools"))
import js_native_login_echo_probe as P
from js_native_duplicate_login_probe import _restore_frame, drain, open_game_server

DB = "MuJsAB_f76fde3f358c47ee"
SQLCMD = r"C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\sqlcmd.exe"
ACCOUNT = "jsabot"
PASSWORD = "amon"
SERVER_CODE = 20
GS_NAME = "ABGS"
HWID = "DEADBEEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567-89ABCDEF-01234567"


def sql(statement: str) -> str:
    r = subprocess.run(
        [SQLCMD, "-S", "localhost", "-E", "-I", "-d", DB, "-h", "-1", "-W", "-Q", statement],
        capture_output=True, text=True)
    if r.returncode != 0:
        print("   SQL ERROR:", (r.stderr or r.stdout).strip()[:220])
    return (r.stdout or "").strip()


def restore_row() -> None:
    # Self-heal: rebuild the fixture row from the delivery schema when it is gone.
    sql("""DECLARE @cols nvarchar(max);
           SELECT @cols = STUFF((SELECT ',' + QUOTENAME(c.name)
                 FROM MuOnline.sys.columns c WHERE c.object_id = OBJECT_ID('MuOnline.dbo.MEMB_INFO')
                 ORDER BY c.column_id FOR XML PATH(''), TYPE).value('.','nvarchar(max)'),1,1,'');
           EXEC(N'SET IDENTITY_INSERT MEMB_INFO ON; INSERT INTO MEMB_INFO ('+@cols+N') SELECT '+@cols+
                N' FROM MuOnline.dbo.MEMB_INFO WHERE memb___id=N''robot''; SET IDENTITY_INSERT MEMB_INFO OFF;');""")


def reset_rows() -> None:
    sql("DELETE FROM MEMB_STAT;")
    unhide_row()
    if "jsabot" not in read_column():
        restore_row()
    sql("UPDATE MEMB_INFO SET memb___id='jsabot', memb__pwd='amon' WHERE memb___id LIKE 'jsabot%';")
    sql("INSERT INTO MEMB_STAT (memb___id, ConnectStat, ServerName, IP, ConnectTM, OnlineHours, HWID) "
        f"VALUES ('{ACCOUNT}', 1, '{GS_NAME}', '', GETDATE(), 0, '{HWID}');")


def read_column() -> str:
    out = sql(f"SELECT memb___id, memb__pwd FROM MEMB_INFO WHERE memb___id LIKE 'jsabot%';")
    return out.splitlines()[0] if out else "(no row)"


def hide_row() -> None:
    # Renaming keeps the row (and every other column) intact while making the
    # login's "WHERE memb___id='jsabot'" lookup return nothing.
    sql("UPDATE MEMB_INFO SET memb___id='jsabotZ' WHERE memb___id='jsabot';")


def unhide_row() -> None:
    sql("UPDATE MEMB_INFO SET memb___id='jsabot' WHERE memb___id='jsabotZ';")


def request(sock: socket.socket, frame: bytes) -> tuple[int | None, int]:
    sock.sendall(bytes(frame))
    deadline = time.time() + 4.0
    while time.time() < deadline:
        try:
            chunk = sock.recv(65536)
        except (TimeoutError, OSError):
            return None, 0
        if not chunk:
            return None, 0
        for start in range(0, len(chunk) - 46):
            if chunk[start] == 0xC1 and chunk[start + 46] in (0, 1, 2, 3, 4, 25, 26):
                if start + 0x50 <= len(chunk):
                    return chunk[start + 46], 0x50
    return None, 0


def one(port: int, label: str) -> None:
    print(f"\n### {label} :{port}")
    reset_rows()
    print(f"   column before 0x40 = {read_column()!r}")
    sock = socket.create_connection(("127.0.0.1", port), timeout=8)
    sock.sendall(P.build_registration(GS_NAME, SERVER_CODE, port, 1))
    time.sleep(0.35)
    drain(sock)

    restore_status, _ = request(sock, _restore_frame(ACCOUNT, 1, SERVER_CODE))
    print(f"   1) 0x40 restore -> [46]={restore_status}  (record built, +0x48 copy = column)")

    hide_row()
    print(f"   2) MEMB_INFO row hidden; column now {read_column()!r}; record still in memory")

    login_status, _ = request(sock, P.build_login(ACCOUNT, PASSWORD, SERVER_CODE))
    print(f"   3) 0x01 with the record's own password -> [46]={login_status}")
    verdict = {2: "FRESH COLUMN READ (no row -> status 2)",
               0: "RECORD COPY USED (would have matched the column only by chance)",
               3: "RECORD COPY USED + duplicate branch",
               1: "RECORD COPY USED + success"}.get(login_status, "no answer / other")
    print(f"   => {verdict}")

    sock.close()
    time.sleep(0.3)
    reset_rows()


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--label", default="run")
    parser.add_argument("--ports", default="55975:native,55985:rewrite")
    args = parser.parse_args()
    for item in args.ports.split(","):
        port, name = item.split(":")
        one(int(port), f"{args.label} {name}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
