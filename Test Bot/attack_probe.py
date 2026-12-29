# -*- coding: utf-8 -*-
"""一次连接完成：登录 → 找最近怪 → 读技能表 → 发技能攻击 → 收帧。

用法（仓库根执行）:
    python "Test Bot/attack_probe.py" [--skill 45] [--dry]
    python "Test Bot/attack_probe.py" --account 2222 --password 2222 --char Knight500

2026-11-04 实测：bot1(1 级) 发 skill=45 **静默无回帧**（被 sub_140463800 资格门拒）。
⚠ 别把登录/进图期的 `C1 04 0F` 当回执 —— 它不发帧也会到（地图属性）。
"""
import argparse, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import mu_client_bot as bot  # noqa: E402

PID = int(os.environ.get("MU_GS_PID", "34504"))
HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"


def login(a, attempts=3, backoff=25.0):
    last = None
    for i in range(attempts):
        try:
            gc = bot.GsClient("127.0.0.1", a.port)
            gc.read_frame(3)
            gc.login(a.account, a.password, HWID)
            gc.select_char(a.char)
            gc.drain(4.0)
            return gc
        except Exception as e:  # noqa: BLE001
            last = e
            print(f"[!] login fail {i+1}/{attempts}: {type(e).__name__}: {e}")
            time.sleep(backoff)
    raise last


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--skill", type=int, default=45)
    ap.add_argument("--account", default="robot")
    ap.add_argument("--password", default="1111")
    ap.add_argument("--char", default="bot1")
    ap.add_argument("--port", type=int, default=55901)
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()

    p = w.Proc(PID)
    gc = None
    try:
        gc = login(a)
        time.sleep(1.0)
        slot, ptr, st = w.find_obj(p, a.char, want_state=3)
        if not ptr:
            print("[x] no object"); return 2
        me_x, me_y = p.u16(ptr + 386), p.u16(ptr + 388)
        print(f"[i] self slot={slot} obj={hex(ptr)} state={st} pos=({me_x},{me_y})")

        tab = p.u64(ptr + 1000)
        skills = []
        if tab:
            for i in range(82):
                rec = p.read(tab + 32 * i, 16)
                if not rec:
                    break
                sk = int.from_bytes(rec[12:14], "little")
                if sk != 0xFFFF:
                    skills.append((i, sk, rec[0]))
        print("[i] skills:", skills)

        cands = []
        for s in range(0, 20000):
            q = p.u64(w.GOBJ_BASE + s * 8)
            if not q or p.u32(q + 24) != 3:
                continue
            if p.u16(q + 128) == 1:
                continue
            x, y = p.u16(q + 352), p.u16(q + 354)
            d = ((x - me_x) ** 2 + (y - me_y) ** 2) ** 0.5
            nm = p.read(q + 142, 16)
            cands.append((d, s, q, x, y, nm.split(b"\0")[0][:14] if nm else b"?"))
        cands.sort()
        print(f"[i] mobs={len(cands)} nearest:")
        for d, s, q, x, y, nm in cands[:5]:
            print(f"     d={d:6.1f} slot={s:<6} pos=({x},{y}) {nm}")
        if not cands:
            print("[x] no mob"); return 3

        d, tslot, tq, tx, ty, nm = cands[0]
        tgt = tslot
        sk = a.skill
        body = bytes([(tgt >> 8) & 0xFF, (sk >> 8) & 0xFF, tgt & 0xFF, sk & 0xFF])
        fr = bytes([0xC1, 3 + len(body), 0x32]) + body
        print(f"[i] target slot={tgt} ({nm}) skill={sk}")
        print(f"[tx] {fr.hex(' ')}")
        if a.dry:
            return 0

        hp_off = 0x138
        def hp(q):
            v = p.read(q + hp_off, 4)
            return int.from_bytes(v, "little") if v else None
        print("[i] target hp before", hp(tq), " own hp", hp(ptr))
        gc.send_plain(fr)
        gc.drain(2.5, on_frame=lambda f: print(f"   [rx] {f.hex(' ')}"))
        time.sleep(0.4)
        print("[i] target hp after ", hp(tq), " own hp", hp(ptr))
        print("[i] own o536", p.read(ptr + 536, 1)[0], " o356", p.read(ptr + 356, 1)[0])
        return 0
    finally:
        if gc:
            gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
