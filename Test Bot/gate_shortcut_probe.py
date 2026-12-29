# -*- coding: utf-8 -*-
"""试 sub_140463800 的短路门：obj+1020==skill 且 obj+1028!=0 ⇒ 直接放行。

流程：登录 → 读技能记录 type(≠263?) → 写 obj+1020/1028 → 发技能帧 → 收帧 → 恢复。

用法:
    python "Test Bot/gate_shortcut_probe.py" --help     # 只打印说明，不登录
    python "Test Bot/gate_shortcut_probe.py"            # 直接执行（会登录，注意 accept 限流）
"""
import ctypes, ctypes.wintypes as wt, os, sys, time

if "--help" in sys.argv or "-h" in sys.argv:
    print(__doc__)
    raise SystemExit(0)

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import mu_client_bot as bot  # noqa: E402

PID = int(os.environ.get("MU_GS_PID", "34504"))
HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
ACCESS = 0x0010 | 0x0400 | 0x0020 | 0x0008
# ★ 原版 GS 的 accept 限流是**按源 IP** 的（实测 127.0.0.1 被 reset 时 192.168.x 全通）
GS_HOST = os.environ.get("MU_GS_HOST", "127.0.0.1")

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
k32.OpenProcess.restype = wt.HANDLE
k32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
k32.ReadProcessMemory.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                  ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k32.WriteProcessMemory.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_void_p,
                                   ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k32.CloseHandle.argtypes = [wt.HANDLE]


class RW:
    def __init__(self, pid):
        self.h = k32.OpenProcess(ACCESS, False, pid)
        if not self.h:
            raise OSError("OpenProcess: %d" % ctypes.get_last_error())

    def read(self, addr, size):
        buf = ctypes.create_string_buffer(size)
        got = ctypes.c_size_t(0)
        ok = k32.ReadProcessMemory(self.h, ctypes.c_void_p(addr), buf, size, ctypes.byref(got))
        return buf.raw if ok and got.value == size else None

    def write(self, addr, data):
        buf = ctypes.create_string_buffer(data, len(data))
        got = ctypes.c_size_t(0)
        ok = k32.WriteProcessMemory(self.h, ctypes.c_void_p(addr), buf, len(data), ctypes.byref(got))
        return bool(ok) and got.value == len(data)

    def r(self, addr, size, signed=False):
        d = self.read(addr, size)
        return int.from_bytes(d, "little", signed=signed) if d else None

    # walk_probe.find_obj 需要这三个
    def u16(self, addr):
        return self.r(addr, 2)

    def u32(self, addr):
        return self.r(addr, 4)

    def u64(self, addr):
        return self.r(addr, 8)

    def close(self):
        if self.h:
            k32.CloseHandle(self.h)
            self.h = None


def login(attempts=1, backoff=0.0):
    last = None
    for i in range(attempts):
        try:
            gc = bot.GsClient(GS_HOST, 55901)
            gc.read_frame(3)
            gc.login("robot", "1111", HWID)
            gc.select_char("bot1")
            gc.drain(4.0)
            return gc
        except Exception as e:  # noqa: BLE001
            last = e
            print(f"[!] login fail {i+1}/{attempts}: {type(e).__name__}: {e}")
            time.sleep(backoff)
    raise last


p = RW(PID)
gc = None
try:
    gc = login()
    time.sleep(1.0)
    slot, ptr, st = w.find_obj(p, "bot1", want_state=3)
    if not ptr:
        print("[x] no obj"); raise SystemExit(2)
    print(f"[i] self slot={slot} obj={hex(ptr)}")

    tab = p.r(ptr + 1000, 8)
    print(f"[i] skill table ptr = {hex(tab) if tab else None}")
    if tab:
        rec = p.read(tab, 16)
        print(f"[i] slot0 rec = {rec.hex(' ') if rec else None}  "
              f"skill={int.from_bytes(rec[12:14],'little')} type={int.from_bytes(rec[10:12],'little')}")

    old_1020 = p.r(ptr + 1020, 2)
    old_1028 = p.r(ptr + 1028, 4)
    print(f"[i] before: obj+1020={old_1020} obj+1028={old_1028}")

    ok1 = p.write(ptr + 1020, (45).to_bytes(2, "little"))
    ok2 = p.write(ptr + 1028, (1).to_bytes(4, "little"))
    print(f"[i] write 1020=45 -> {ok1} (read {p.r(ptr+1020,2)}); 1028=1 -> {ok2} (read {p.r(ptr+1028,4)})")

    # 最近怪
    me_x, me_y = p.r(ptr + 386, 2), p.r(ptr + 388, 2)
    cands = []
    for s in range(0, 20000):
        q = p.r(w.GOBJ_BASE + s * 8, 8)
        if not q or p.r(q + 24, 4) != 3:
            continue
        if p.r(q + 128, 2) == 1:
            continue
        x, y = p.r(q + 352, 2), p.r(q + 354, 2)
        cands.append((((x - me_x) ** 2 + (y - me_y) ** 2) ** 0.5, s))
    cands.sort()
    tgt = cands[0][1] if cands else 0
    print(f"[i] target slot={tgt} d={cands[0][0]:.1f}" if cands else "[i] no mob")

    gc.drain(1.0, on_frame=lambda f: None)
    body = bytes([(tgt >> 8) & 0xFF, 0x00, tgt & 0xFF, 0x2D])
    fr = bytes([0xC1, 3 + len(body), 0x32]) + body
    got = []
    gc.send_plain(fr)
    print("[tx]", fr.hex(" "))
    gc.drain(2.0, on_frame=lambda f: got.append(f.hex(" ")))
    print("[rx]", got)
    print(f"[i] after : obj+1020={p.r(ptr+1020,2)} obj+1028={p.r(ptr+1028,4)}")

    p.write(ptr + 1020, old_1020.to_bytes(2, "little"))
    p.write(ptr + 1028, old_1028.to_bytes(4, "little"))
    print(f"[i] restored 1020={p.r(ptr+1020,2)} 1028={p.r(ptr+1028,4)}")
finally:
    if gc:
        gc.close()
    p.close()
