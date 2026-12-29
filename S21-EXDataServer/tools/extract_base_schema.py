"""Extract EXDS's SQL objects from the locally supplied MuOnline schema dump.

No connection or credentials are used. Existing objects are preserved; the S21
seven-argument upgrade in sql/001 must run after this S20.2-derived baseline.
"""
import argparse
import hashlib
import re
from pathlib import Path

TABLES = {
    "T_FriendMain", "T_FriendList", "T_WaitFriend", "T_FriendMail",
    "PersonalShopRenewalList", "CashShopData", "PentagramJewel", "WingCoreItem",
    "PartyRenewaInfo", "PartyRenewalMemberList", "T_PartyMatchingRecruitInfo",
    "T_PartyMatching", "T_WaitPartyMatching",
    # Dependencies of WZ_UserGuidCreate / WZ_WriteMail / GremoryCaseAddItem.
    "T_CGuid", "Character", "GremoryCase",
}
PROCEDURES = {
    "WZ_UserGuidCreate", "WZ_WaitFriendAdd", "WZ_WaitFriendDel", "WZ_FriendAdd", "WZ_FriendDel",
    "WZ_WriteMail", "WZ_DelMail", "GremoryCaseAddItem", "WZ_DeleteWaitPartyMatchingList",
    "WZ_InsertPartyMatchingList", "WZ_GetPartyMatchingList", "WZ_GetPartyMatchingListCount",
    "WZ_GetPartyMatchingListJoinAble", "WZ_GetPartyMatchingListJoinAbleTotalCount",
    "WZ_GetPartyMatchingListKeyword", "WZ_GetPartyMatchingRandom", "WZ_GetPartyMatchingWaitList",
    "WZ_GetPartyMatchingWaitListForLeader", "WZ_GetPartyMatchingWaitMemberInfo",
    "WZ_InsertWaitPartyMatching", "WZ_UpdatePartyMatchingList", "WZ_UpdatePartyMatchingMemberCount",
    "WZ_DeletePartyMatchingList", "WZ_GetPartyMatchingPassWordInfo",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    raw = args.source.read_bytes()
    source = raw.decode("utf-8-sig")
    batches = re.split(r"(?im)^GO\s*$", source)
    found_tables, found_procedures = set(), set()
    creates, defaults, procedures = [], [], []
    for batch in batches:
        match = re.search(r"CREATE TABLE \[dbo\]\.\[([^]]+)\]", batch, re.I)
        if match and match[1] in TABLES:
            name = match[1]
            found_tables.add(name)
            creates.append(f"IF OBJECT_ID(N'dbo.{name}', N'U') IS NULL\nBEGIN\n{batch.strip()}\nEND;\nGO\n")
            continue
        match = re.search(r"CREATE\s+PROC(?:EDURE)?\s+\[dbo\]\.\[([^]]+)\]", batch, re.I)
        if match and match[1] in PROCEDURES:
            name = match[1]
            found_procedures.add(name)
            # SQL Server 2014: first statement in its own dynamic batch.
            definition = batch.strip().replace("'", "''")
            procedures.append(f"IF OBJECT_ID(N'dbo.{name}', N'P') IS NULL\n    EXEC(N'{definition}');\nGO\n")
            continue
        match = re.search(r"ALTER TABLE \[dbo\]\.\[([^]]+)\].*\bDEFAULT\b.*\bFOR \[([^]]+)\]", batch, re.I | re.S)
        if match and match[1] in TABLES:
            name, column = match[1], match[2]
            defaults.append(
                "IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d JOIN sys.columns c "
                "ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id "
                f"WHERE d.parent_object_id=OBJECT_ID(N'dbo.{name}') AND c.name=N'{column}')\n"
                f"    {batch.strip()};\nGO\n")
    if found_tables != TABLES or found_procedures != PROCEDURES:
        raise SystemExit(f"Missing tables={TABLES-found_tables}; procedures={PROCEDURES-found_procedures}")
    header = (
        "-- EXDS baseline: 13 directly used tables + 3 procedure dependency tables; 24 procedures.\n"
        f"-- Extracted from {args.source.as_posix()}\n"
        f"-- Source SHA256: {hashlib.sha256(raw).hexdigest()}\n"
        "-- For a selected MuOnline-compatible database. No USE, player data, DROP, or ALTER PROCEDURE.\n"
        "-- Existing objects are preserved. Apply 001_wait_party_matching_s21.sql next, then 002.\n"
        "-- Character is a shared GS table; its complete supplied definition is preserved.\n"
        "SET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;\nSET XACT_ABORT ON;\nGO\n"
    )
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(header + "\n".join(creates + defaults + procedures), encoding="utf-8")
    print(f"Generated {args.output}: {len(creates)} tables, {len(defaults)} defaults, {len(procedures)} procedures")


if __name__ == "__main__":
    main()
