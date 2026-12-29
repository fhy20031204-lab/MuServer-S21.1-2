# -*- coding: utf-8 -*-
"""出城打怪并观测：对比技能回帧 + 扫怪物对象找 HP 偏移。

用法（仓库根执行）:
    python "Test Bot/attack_observe.py" [--skill 45] [--casts 3]
环境变量: MU_GS_PID / MU_GS_HOST
"""
import argparse, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import mu_client_bot as bot  # noqa: E402

HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
SCAN_LO, SCAN_HI = 0x00, 0x300


def login(host, acc, pwd, char):
    gc = bot.GsClient(host, 55901)
    gc.read_frame(3)
    gc.login(acc, pwd, HWID)
    gc.select_char(char)
    gc.drain(4.0)
    return gc


def walk_steps(gc, p, ptr, direction, n):
    moved = 0
    for _ in range(n):
        x, y = p.u16(ptr + 386), p.u16(ptr + 388)
        body = bytes([x & 0xFF, y & 0xFF, ((direction & 7) << 4) | 1, (direction & 7) << 4])
        gc.send_plain(bytes([0xC1, 3 + len(body), 0xA2]) + body)
        gc.drain(0.22, on_frame=lambda f: None)
        time.sleep(0.1)
        if (p.u16(ptr + 386), p.u16(ptr + 388)) != (x, y):
            moved += 1
    return moved


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--account", default="robot")
    ap.add_argument("--password", default="1111")
    ap.add_argument("--char", default="bot1")
    ap.add_argument("--skill", type=int, default=45)
    ap.add_argument("--casts", type=int, default=3)
    ap.add_argument("--out-town", type=int, default=16, help="先往南走多少步")
    a = ap.parse_args()

    pid = int(os.environ.get("MU_GS_PID", "34504"))
    host = os.environ.get("MU_GS_HOST", "127.0.0.1")
    p = w.Proc(pid)
    gc = None
    try:
        gc = login(host, a.account, a.password, a.char)
        time.sleep(1.0)
        slot, ptr, st = w.find_obj(p, a.char, want_state=3)
        if not ptr:
            print("[x] no obj"); return 2
        x0, y0 = p.u16(ptr + 386), p.u16(ptr + 388)
        print(f"[i] {a.char} slot={slot} pos=({x0},{y0})")

        if y0 < 145:
            mv = walk_steps(gc, p, ptr, 5, a.out_town)
            print(f"[i] walked south {mv} steps -> ({p.u16(ptr+386)},{p.u16(ptr+388)})")

        me_x, me_y = p.u16(ptr + 386), p.u16(ptr + 388)

        def nearest_mob():
            best = None
            for s in range(0, 20000):
                q = p.u64(w.GOBJ_BASE + s * 8)
                if not q or p.u32(q + 24) != 3 or p.u16(q + 128) != 2:
                    continue
                tx, ty = p.u16(q + 352), p.u16(q + 354)
                d = ((tx - me_x) ** 2 + (ty - me_y) ** 2) ** 0.5
                if best is None or d < best[0]:
                    best = (d, s, q)
            return best

        nm = nearest_mob()
        if not nm:
            print("[x] no mob"); return 3
        d, tslot, tq = nm
        name = (p.read(tq + 142, 16) or b"").split(b"\x00")[0]
        print(f"[i] target slot={tslot} d={d:.1f} name={name}")

        base = p.read(tq + SCAN_LO, SCAN_HI - SCAN_LO)
        print(f"[i] snapshot {hex(SCAN_LO)}..{hex(SCAN_HI)} = {base.hex(' ') if base else None}")

        for i in range(a.casts):
            # 每发一次前重新定位目标（它可能移动/死亡）
            nm = nearest_mob()
            if not nm:
                print(f"[cast {i}] no mob left"); break
            d, tslot, tq = nm
            body = bytes([(tslot >> 8) & 0xFF, (a.skill >> 8) & 0xFF, tslot & 0xFF, a.skill & 0xFF])
            fr = bytes([0xC1, 3 + len(body), 0x32]) + body
            got = []
            gc.send_plain(fr)
            gc.drain(1.4, on_frame=lambda f: got.append(f.hex(" ")))
            cur = p.read(tq + SCAN_LO, SCAN_HI - SCAN_LO)
            diff = []
            if base and cur:
                for k in range(min(len(base), len(cur))):
                    if base[k] != cur[k]:
                        diff.append(f"+{hex(SCAN_LO+k)}:{base[k]:02x}->{cur[k]:02x}")
            print(f"[cast {i}] tgt={tslot} d={d:.1f} tx={fr.hex(' ')}")
            print(f"          rx={got}")
            print(f"          objdiff({len(diff)}): {' '.join(diff[:12])}")
            time.sleep(0.5)
        return 0
    finally:
        if gc:
            gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
