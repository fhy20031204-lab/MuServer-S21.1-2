# -*- coding: utf-8 -*-
"""走路帧 0xA2 静态定案的活体验证（读原版 GS 对象坐标 + 发一帧 + 再读）。

静态依据（`sub_14041CED0`，内码 0xD7）：
    X      = p[3]                       payload[0]
    Y      = p[4]                       payload[1]
    dir0   = p[5] >> 4                  payload[2] 高 4 位（18 方向表 0..7）
    steps  = p[5] & 0xF                 payload[2] 低 4 位
    dirs   = p[6..]                     每字节两个方向，高 4 位先
落地写点：obj+352/354 = 起点；obj+386/388 = 终点；obj+356 = 首方向
广播帧：  C1 08 3D <slot_hi> <slot_lo> <finalX> <finalY> <dir0<<4>
方向表 word_140826940（8 项，索引=方向）：
    0(-1,-1) 1(0,-1) 2(1,-1) 3(1,0) 4(1,1) 5(0,1) 6(-1,1) 7(-1,0)

用法（在仓库根执行）:
    python "Test Bot/walk_probe.py" --pid <GS_PID> [--dir 3] [--steps 1] [--dry]
"""
import argparse, ctypes, ctypes.wintypes as wt, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mu_client_bot as bot  # noqa: E402

GOBJ_BASE = 0x14A0FAE38
STATE_OFF = 0x18
NAME_OFF = 142
PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400

DIRS = [(-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0)]

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
k32.OpenProcess.restype = wt.HANDLE
k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
k32.ReadProcessMemory.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                  ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k32.CloseHandle.argtypes = [wt.HANDLE]


class Proc:
    def __init__(self, pid):
        self.h = k32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)
        if not self.h:
            raise OSError("OpenProcess failed: %d" % ctypes.get_last_error())

    def read(self, addr, size):
        buf = ctypes.create_string_buffer(size)
        got = ctypes.c_size_t(0)
        ok = k32.ReadProcessMemory(self.h, ctypes.c_void_p(addr), buf, size, ctypes.byref(got))
        return buf.raw if ok and got.value == size else None

    def u64(self, addr):
        d = self.read(addr, 8)
        return struct.unpack("<Q", d)[0] if d else None

    def u32(self, addr):
        d = self.read(addr, 4)
        return struct.unpack("<I", d)[0] if d else None

    def u16(self, addr):
        d = self.read(addr, 2)
        return struct.unpack("<H", d)[0] if d else None

    def close(self):
        if self.h:
            k32.CloseHandle(self.h)
            self.h = None


def find_obj(p, name, want_state=3):
    """扫 [23000,26000) 找名字匹配且 state==want_state 的对象，返回 (slot, ptr, state)。"""
    want = name.encode()
    fallback = (None, None, None)
    for slot in range(23000, 26000):
        ptr = p.u64(GOBJ_BASE + slot * 8)
        if not ptr:
            continue
        blob = p.read(ptr + NAME_OFF, 32)
        if blob and blob.split(b"\0")[0] == want:
            st = p.u32(ptr + STATE_OFF)
            if st == want_state:
                return slot, ptr, st
            if fallback[0] is None:
                fallback = (slot, ptr, st)
    return fallback


def snapshot(p, ptr):
    return {
        "obj": hex(ptr),
        "state": p.u32(ptr + STATE_OFF),
        "o352_x": p.u16(ptr + 352),
        "o354_y": p.u16(ptr + 354),
        "o380": p.u16(ptr + 380),
        "o386_x": p.u16(ptr + 386),
        "o388_y": p.u16(ptr + 388),
        "o396": p.u32(ptr + 396),
        "o400": p.u32(ptr + 400),
        "o356": p.read(ptr + 356, 1)[0] if p.read(ptr + 356, 1) else None,
    }


def login_with_retry(a, attempts=3, backoff=25.0):
    """原版 GS 的 accept 有连接速率窗口（实测 reset 后 ~20-30s 自恢复）。
    一次登录、多帧复用，才是绕开它的正路；这里是兜底。"""
    last = None
    for i in range(attempts):
        try:
            gc = bot.GsClient("127.0.0.1", 55901)
            gc.read_frame(3)
            gc.login(a.account, a.password,
                     "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01")
            gc.select_char(a.char)
            gc.drain(4.0)
            return gc
        except (ConnectionError, OSError, RuntimeError) as e:
            last = e
            print(f"[!] 连接失败({i + 1}/{attempts}): {type(e).__name__}: {e}；{backoff:.0f}s 后重试")
            time.sleep(backoff)
    raise last


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pid", type=int, required=True)
    ap.add_argument("--account", default="robot")
    ap.add_argument("--password", default="1111")
    ap.add_argument("--char", default="bot1")
    ap.add_argument("--dir", type=int, default=3, choices=range(0, 8))
    ap.add_argument("--steps", type=int, default=1, choices=range(0, 8))
    ap.add_argument("--repeat", type=int, default=1, help="同一连接内连发多少帧")
    ap.add_argument("--interval", type=float, default=0.7, help="帧间隔秒")
    ap.add_argument("--rotate", action="store_true", help="每帧换方向（顺时针走一圈）")
    ap.add_argument("--dry", action="store_true", help="只读坐标，不发帧")
    a = ap.parse_args()

    p = Proc(a.pid)
    gc = None
    try:
        slot, ptr, st = find_obj(p, a.char)
        if ptr is None or st != 3:
            print(f"[i] {a.char} 不在游戏内(state={st})，登录")
            gc = login_with_retry(a)
            time.sleep(1.0)
            slot, ptr, st = find_obj(p, a.char)
            if ptr is None or st != 3:
                print(f"[x] 登录后 state={st}，仍不可用")
                return 2
        else:
            print(f"[i] {a.char} 已在线但没有本进程会话 ⇒ 无法发帧；先断开再跑")
            return 3

        print(f"[i] slot={slot} state={st}")
        before = snapshot(p, ptr)
        print("[before]", before)

        if a.dry:
            return 0

        hit = 0
        for n in range(a.repeat):
            cur = snapshot(p, ptr)
            x, y = cur["o386_x"], cur["o388_y"]
            d = ((a.dir + n) % 8) if a.rotate else a.dir
            dx, dy = DIRS[d]
            steps = a.steps
            payload = bytes([x & 0xFF, y & 0xFF,
                             ((d & 0xF) << 4) | (steps & 0xF),
                             (d & 0xF) << 4])
            # ★ 0xA2 没有 sub：head 之后直接是 X。活体反证见 evidence/walk_0xA2_20261104.json
            #   （带 sub 时 GS 日志报 [AntiHack] Map Move Distance，因为 p[3]=sub 被当 X）
            frame = bytes([0xC1, 3 + len(payload), 0xA2]) + payload
            ex, ey = (x + dx * steps) & 0xFF, (y + dy * steps) & 0xFF
            print(f"[tx {n}] {frame.hex(' ')}  from=({x},{y}) dir={d} expect=({ex},{ey})")
            try:
                gc.send_plain(frame)
                # ⚠ GsClient.drain 返回 int（字节数），不是帧列表 —— 收帧要用 on_frame
                gc.drain(max(0.4, a.interval * 0.8),
                         on_frame=lambda f: print(f"   [rx] {f.hex(' ')}"))
                time.sleep(0.25)
                aft = snapshot(p, ptr)
            except Exception as e:  # noqa: BLE001
                print(f"[!] 第 {n} 帧中断: {type(e).__name__}: {e}")
                break
            ok = (aft["o386_x"] == ex and aft["o388_y"] == ey)
            hit += 1 if ok else 0
            print(f"[after {n}] o352=({aft['o352_x']},{aft['o354_y']}) "
                  f"o386=({aft['o386_x']},{aft['o388_y']}) o356={aft['o356']} "
                  f"o396={aft['o396']} o400={aft['o400']}  {'HIT' if ok else 'MISS'}")
            time.sleep(a.interval)

        print(f"[verdict] {hit}/{a.repeat} 帧命中终点预测")
        return 0 if hit == a.repeat else 1
    finally:
        if gc:
            gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
