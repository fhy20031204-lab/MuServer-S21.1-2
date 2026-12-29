# -*- coding: utf-8 -*-
"""八方向可走性探针（2026-11-05）：当前位置哪几个方向能走一格。

背景：`damage_watch` 首跑南行 12 步 **0 位移** —— 大概率是那一格南向是墙/水。
本探针每个方向只发一帧 `C1 07 A2 <x> <y> <dir<<4|1> <dir<<4>`，
用内存通道读位移判定（内存这里只作「步子对不对」的标定，不参与协议推断）。

用法（仓库根执行）:
    python "Test Bot/walk_dirs.py" --pid 30572
产物: evidence/walk_dirs_<日期>.json
"""
import argparse
import json
import sys
import time

import os

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import bot_session as bs  # noqa: E402
import config  # noqa: E402

DIRS = {0: "NW", 1: "N", 2: "NE", 3: "E", 4: "SE", 5: "S", 6: "SW", 7: "W"}
DELTA = {0: (-1, -1), 1: (0, -1), 2: (1, -1), 3: (1, 0), 4: (1, 1), 5: (0, 1), 6: (-1, 1), 7: (-1, 0)}


def main():
    ap = argparse.ArgumentParser(description="八方向一步可走性探针")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--pid", type=int, default=config.GS_PID)
    ap.add_argument("--dirs", default="0,1,2,3,4,5,6,7")
    a = ap.parse_args()

    s = bs.Session(a.host, a.port, a.account, heartbeat=20, log_name="walk_dirs.jsonl")
    s.attach_mem(a.pid)
    results = []
    try:
        s.ensure_open()
        pos0 = s.pos()
        print(f"[i] 起点 {pos0}")
        if not pos0:
            print("[x] 内存里找不到自己（state≠3）")
            return 2
        for d in [int(x) for x in a.dirs.split(",")]:
            before = s.pos()
            if not before:
                break
            x, y = before[0], before[1]
            s.send_raw(0xA2, bytes([x & 0xFF, y & 0xFF, ((d & 7) << 4) | 1, (d & 7) << 4]))
            time.sleep(0.45)
            after = s.pos()
            moved = bool(after) and (after[0], after[1]) != (x, y)
            dx, dy = DELTA[d]
            expect = ((x + dx) & 0xFF, (y + dy) & 0xFF)
            got = (after[0], after[1]) if after else None
            results.append({"dir": d, "name": DIRS[d], "from": [x, y], "expect": list(expect),
                            "got": list(got) if got else None, "moved": moved,
                            "match_expect": moved and got == expect})
            print(f"   dir {d}({DIRS[d]:2s}) from=({x},{y}) expect={expect} got={got} moved={moved}")
            time.sleep(0.25)
    finally:
        s.close()

    ok = [r for r in results if r["match_expect"]]
    out = {"probe": "八方向一步可走性", "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "start": list(pos0[:2]) if pos0 else None, "results": results,
           "walkable": [r["name"] for r in ok], "verdict": f"{len(ok)}/{len(results)} 方向按方向表位移"}
    path = config.evidence_path("walk_dirs_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
    print("[i] 结论:", out["verdict"], "可走:", out["walkable"])
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account=s.account)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())