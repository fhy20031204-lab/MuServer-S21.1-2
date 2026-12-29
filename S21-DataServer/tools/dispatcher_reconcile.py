#!/usr/bin/env python3
"""Reconcile normalized native route keys with an actual --dispatch-inventory dump.

This checks reachability only. It deliberately does not infer SQL semantics from
table names, neighboring registrations, or source-file text. Shared-label effects
are recorded in the reviewed overlay rather than assigned to their lexical case.
No files are changed unless --out is supplied; no network/DB access is performed.
"""
import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PROFILE = ROOT / "reverse-artifacts/analysis_outputs/ds_headmap_full.json"
OVERLAY = ROOT / "S21-DataServer/docs/dispatcher_route_overlay.json"


def native_key(head, sub):
    return int(head, 16), None if sub == "-" else int(sub, 16)


def display(key):
    head, sub = key
    return f"{head:02X}/" + ("-" if sub is None else f"{sub:02X}")


def build_routes(profile, overlay):
    old = {native_key(row["head"], row["sub"]) for row in profile}
    retired = {(int(head, 16), None) for head in overlay["retired_aggregate_heads"]}
    added = {native_key(*key.split("/")) for key in overlay["added_keys"]}
    if not retired <= old:
        raise ValueError("retired parent key missing from native baseline")
    return old, (old | added) - retired


def reconcile(profile, overlay, inventory):
    old, routes = build_routes(profile, overlay)
    registrations = {}
    for entry in inventory:
        key = (entry["Head"], entry["SubHead"])
        if not isinstance(key[0], int) or not 0 <= key[0] <= 255:
            raise ValueError("invalid registration head")
        if key[1] is not None and (not isinstance(key[1], int) or not 0 <= key[1] <= 255):
            raise ValueError("invalid registration sub")
        if key in registrations:
            raise ValueError("duplicate runtime key: " + display(key))
        registrations[key] = entry["Handler"]
    required_exact = {native_key(*key.split("/")) for key in overlay["required_exact_keys"]}
    branch_maps = overlay.get("reviewed_branch_maps", {})
    rows = []
    for key in sorted(routes, key=lambda key: (key[0], -1 if key[1] is None else key[1])):
        effect = overlay["reviewed_effects"].get(display(key), {})
        handler = registrations.get(key)
        match = "exact"
        if handler is None and key[1] is not None and key not in required_exact:
            handler = registrations.get((key[0], None))
            match = "head-wildcard"
        if handler is not None:
            state = "registered"
        elif effect.get("effect") == "native-counter-only":
            state = "native_counter_only_unmapped"
        elif key[1] is None and any(head == key[0] for head, sub in registrations):
            # Some old head-level records delegate sub dispatch to another function.
            # Presence of children does not prove equivalence for the entire head; a
            # reviewed branch map does, but only when every native branch is registered.
            branch_map = branch_maps.get(f"{key[0]:02X}")
            if branch_map is not None and all(
                    (key[0], None if sub == "-" else int(sub, 16)) in registrations
                    for sub in branch_map["branches"]):
                state = "branch_map_reviewed"
            else:
                state = "head_sub_mapping_requires_review"
        else:
            state = "missing_registration"
        rows.append({"key": display(key), "state": state,
                     "handler": handler, "match": match if handler else None,
                     "reviewed_native_effect": effect or branch_maps.get(f"{key[0]:02X}") or None})
    counts = {state: sum(row["state"] == state for row in rows) for state in (
        "registered", "missing_registration", "head_sub_mapping_requires_review",
        "branch_map_reviewed", "native_counter_only_unmapped")}
    missing_required = sorted(display(key) for key in required_exact if key not in registrations)
    return {"baseline_inventory": len(old), "normalized_route_inventory": len(routes),
            "default_sub_branches_separate": overlay["default_sub_branches"],
            "runtime_registrations": len(registrations), "counts": counts,
            "missing_required_exact_keys": missing_required,
            "limitation": "Reachability inventory; not SQL/field/GS-consumer/live-AB equivalence. Head/sub shape and native counter remain separately visible.",
            "routes": rows}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inventory", type=Path, help="JSON produced by DataServer.Rewrite --dispatch-inventory PATH")
    parser.add_argument("--profile", type=Path, default=PROFILE)
    parser.add_argument("--overlay", type=Path, default=OVERLAY)
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    def read(path):
        return json.loads(path.read_text(encoding="utf-8-sig"))
    result = reconcile(read(args.profile), read(args.overlay), read(args.inventory))
    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({key: value for key, value in result.items() if key != "routes"}, ensure_ascii=False, indent=2))
    for row in result["routes"]:
        if row["state"] != "registered":
            print(row["key"], row["state"])
    return 1 if result["counts"]["missing_registration"] or result["missing_required_exact_keys"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
