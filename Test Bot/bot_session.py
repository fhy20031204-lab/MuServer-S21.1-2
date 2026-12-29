# -*- coding: utf-8 -*-
"""常驻会话（P0-2，2026-11-05）—— 一次连接活到底，别再写「登录→发一帧→close」的短命脚本。

为什么要有它：
  1. 原版 accept 按**源 IP** 有时间窗（实测 reset 后 20–30s 自恢复）⇒ 短命脚本天然撞墙；
  2. 每次登录都写 `MEMB_STAT.ConnectStat=1`，异常退出会留下脏状态（README 坑 #4）；
  3. 后面的 L2/L3 需要「持续收帧 + 按 head 分发 + 定时心跳」的骨架，探针脚本复用不了。

三层：
  Session.open()   迎宾 → HWID → 登录（校验 `c1 05 22 fe 01`）→ 角色列表 → 选角 → 等进图首波静默
  Session.tick()   收一帧（超时返回 None）→ 解析 → 按 head 分发 → 活跃帧到期就发 **wire 0x10**
  Session.run()    循环 tick + 断线重连（带 ACCEPT_COOLDOWN 退避）

⚠ 活跃帧（心跳）= **wire 0x10**（→ 内码 0x0E / CGLiveClientRecv）。发 wire 0x0E 会落到内码 0x00 的
  另一个 handler：服务端不刷新活跃 tick，**60 秒整**按 `[60000] Game response error causes conclusion`
  踢线（2026-11-05 实测，GS LOG 与伪码 `sub_1404AF910` 双向确认）。见下方 `HEARTBEAT_HEAD` 注释。

用法（仓库根执行）:
    python "Test Bot/bot_session.py" --minutes 5 --print
    python "Test Bot/bot_session.py" --port 55911 --minutes 2     # 重写侧同一条腿
产物: logs/bot_session.jsonl（逐帧 JSONL：dir/head/sub/len/payload）

⚠ 收帧一律走 read_frame（自带错位自愈 + 信封拆包）；`GsClient.drain()` 返回 int，别拿它当帧表（README 坑 #3）。
"""
import argparse
import collections
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import config  # noqa: E402
import mu_client_bot as bot  # noqa: E402

#: ★ 心跳 = **wire 0x10**，不是 0x0E！
#:   重映射表 `ClientCodeRemap.Map`：wire **0x10 → 内码 0x0E**（CGLiveClientRecv），
#:   而 wire 0x0E → 内码 **0x00**（另一个 handler）—— 后者不刷新活跃 tick，服务端 60s 后照样踢。
#:   真客户端实发帧（`live_plain_L6_2026-10-17.json`，链解码后）= `C1 0C 10 00` + 8B，
#:   38 条 / 66 条上行帧，是它最频繁的上行包。
HEARTBEAT_HEAD = 0x10
HEARTBEAT_PAYLOAD = b"\x00" * 8     # head 之后：1B(0x00) + 8B；实测 latency/speed 检查开关均为 0
#: 服务端「活跃 tick」看门狗（原版 `sub_1404AF910` / gObjSecondProc:6259）：
#:   state ≥ 2 ⇒ 60000ms、state < 2 ⇒ 30000ms 无「游戏响应」即 close，日志
#:   `[60000] Game response error causes conclusion`。刷新它的**唯一**入口就是内码 0x0E。


def heartbeat_frame():
    """心跳明文帧（链编码由 send_plain 负责）。"""
    return bytes([0xC1, 4 + len(HEARTBEAT_PAYLOAD), HEARTBEAT_HEAD, 0x00]) + HEARTBEAT_PAYLOAD


#: **无 sub 的 head**（第 3 字节就是 payload 首字节）—— 全部有实测定案：
#:   0x3D 移动广播（`slot_be + X + Y + dir<<4`）、0x10 心跳、0x0E 活跃回执、
#:   0x42 动作、0x32 技能、0xA2 走路、0x00 拾取。
#: 其余 head 仍按「byte3 = sub」记录；L2 落地后用 head 注册表替换本表。
NO_SUB_HEADS = frozenset({0x3D, 0x10, 0x0E, 0x42, 0x32, 0xA2, 0x00})


def parse_frame(frame):
    """C1 形明文 → dict。无 sub 的族（见 `NO_SUB_HEADS`）`sub=None`，payload 含第 3 字节起的全部。"""
    out = {"raw": frame.hex(" "), "len": len(frame)}
    if len(frame) < 3:
        out.update(type=_hex(frame[0]) if frame else "--", head=None, sub=None, payload="")
        return out
    typ = frame[0]
    if typ == 0xC1:
        out["type"] = "C1"
        head = frame[2]
        out["head"] = _hex(head)
        if len(frame) < 4 or head in NO_SUB_HEADS:
            out.update(sub=None, payload=frame[3:].hex(" "))
            return out
        out.update(sub=_hex(frame[3]), payload=frame[4:].hex(" "))
    elif typ in (0xC2, 0xC4):
        out["type"] = "C2" if typ == 0xC2 else "C4"
        if len(frame) < 5:
            out.update(head=_hex(frame[3]) if len(frame) > 3 else None, sub=None, payload="")
            return out
        out.update(head=_hex(frame[3]), sub=_hex(frame[4]), payload=frame[5:].hex(" "))
    else:
        out.update(type=_hex(typ), head=None, sub=None, payload=frame[1:].hex(" "))
    return out


def _hex(v):
    return "%02X" % v


class Session:
    """一条 GS 会话。线程不安全（单线程 tick），够用且好查。"""

    def __init__(self, host=None, port=None, account=None, password=None, char=None,
                 hwid=None, log_name="bot_session.jsonl", heartbeat=None, verbose=False):
        self.host = host or config.GS_HOST
        self.port = int(port or config.GS_PORT_ORIGINAL)
        self.account = account or config.DEFAULT_ACCOUNT
        pwd, default_char = config.ACCOUNTS.get(self.account, ("1111", self.account))
        self.password = password or pwd
        self.char = char or default_char
        self.hwid = hwid or config.HWID
        self.heartbeat_secs = config.HEARTBEAT_SECS if heartbeat is None else heartbeat
        self.verbose = verbose

        self.gc = None
        self.log_path = config.log_path(log_name) if log_name else None
        self.handlers = collections.defaultdict(list)
        self.rx_by_head = collections.Counter()
        self.tx = 0
        self.rx = 0
        self.reconnects = 0
        self.last_tx = 0.0
        self.entered_at = None
        self.enter_frames = []      # 进图首波（open() 里吃掉的那些帧，调用方可自行回放/解析）
        self._mem = None

    # ---------------- 生命周期 ----------------
    def open(self, enter_timeout=12.0, quiet=0.8):
        """建连直到进图首波静默。失败抛原异常（由 ensure_open / run 的重试接管）。"""
        self.gc = bot.GsClient(self.host, self.port)
        hello = self.gc.read_frame(3)
        self._log("RX", parse_frame(hello))
        self.gc.login(self.account, self.password, self.hwid)     # HWID + 登录 + 校验回执
        self._log("TX", {"note": "login", "account": self.account})
        self.gc.select_char(self.char)                            # 角色列表 + 选角
        self._log("TX", {"note": "select_char", "char": self.char})
        burst = self._wait_enter(enter_timeout, quiet)
        self.enter_frames = burst
        self.entered_at = time.time()
        self.last_tx = time.time()
        return {"hello": hello.hex(" "), "burst": len(burst),
                "burst_heads": [f.get("head") for f in burst[:12]]}

    def _wait_enter(self, timeout, quiet):
        """进图首波：连续 `quiet` 秒没有新帧即认为进图完成（不是固定 4s 硬等）。"""
        out = []
        deadline = time.time() + timeout
        quiet_deadline = None
        while time.time() < deadline:
            fr = self._read(0.25)
            if fr is None:
                if quiet_deadline is None:
                    quiet_deadline = time.time() + quiet
                if time.time() >= quiet_deadline:
                    break
                continue
            quiet_deadline = None
            out.append(fr)
        return out

    def ensure_open(self, attempts=3, cooldown=None):
        """带退避的开会话（原版 accept 时间窗；重写侧其实不需要等）。"""
        cooldown = config.ACCEPT_COOLDOWN if cooldown is None else cooldown
        last = None
        for i in range(attempts):
            try:
                return self.open()
            except (ConnectionError, OSError, TimeoutError, RuntimeError) as e:  # noqa: PERF203
                last = e
                self._safe_close()
                if i + 1 < attempts:
                    self._say(f"[!] open {i + 1}/{attempts} 失败: {type(e).__name__}: {e}"
                              f" —— {cooldown:.0f}s 后重试")
                    time.sleep(cooldown)
        raise last

    def close(self, cleanup=False):
        self._safe_close()
        if cleanup:
            self.cleanup_db()

    def _safe_close(self):
        if self.gc:
            try:
                self.gc.close()
            except Exception:  # noqa: BLE001
                pass
            self.gc = None
        self.gc = None

    @staticmethod
    def cleanup_db(account=None):
        """清 `MEMB_STAT.ConnectStat`（SQL Server 集成认证）。"""
        account = account or config.DEFAULT_ACCOUNT
        sql = config.CLEANUP_SQL.format(account=account)
        import subprocess
        try:
            r = subprocess.run([config.SQLCMD, "-E", "-d", "MuOnline", "-Q", sql],
                               capture_output=True, text=True, timeout=20)
            ok = r.returncode == 0
            return {"ok": ok, "out": (r.stdout or r.stderr or "").strip()[:400]}
        except Exception as e:  # noqa: BLE001
            return {"ok": False, "err": f"{type(e).__name__}: {e}"}

    # ---------------- 收发 ----------------
    def _emit(self, fr):
        self.gc.send_plain(fr)
        self.tx += 1
        self.last_tx = time.time()
        self._log("TX", parse_frame(fr))
        return fr

    def send(self, head, sub=0x00, payload=b""):
        return self._emit(bot_c1(head, sub, payload))

    def send_raw(self, head, data=b""):
        """无 sub 帧：`C1 len <head> <data...>`（走路 0xA2 / 动作 0x42 / 技能 0x32 都是这种）。"""
        body = bytes([head & 0xFF]) + bytes(data)
        if len(body) + 2 > 0xFF:
            fr = bytes([0xC2, (len(body) + 3) >> 8, (len(body) + 3) & 0xFF]) + body
        else:
            fr = bytes([0xC1, len(body) + 2]) + body
        return self._emit(fr)

    def heartbeat(self):
        """发活跃帧（wire 0x10）。服务端会回 `C1 03 0E` 并刷新 60s 看门狗。"""
        return self._emit(heartbeat_frame())

    def _read(self, timeout):
        try:
            fr = self.gc.read_frame(timeout)
        except TimeoutError:
            return None
        self.rx += 1
        f = parse_frame(fr)
        self.rx_by_head[f.get("head") or "--"] += 1
        self._log("RX", f)
        for fn in self.handlers.get(f.get("head"), ()):
            try:
                fn(f)
            except Exception as e:  # noqa: BLE001  处理器炸了不能带走会话
                self._say(f"[!] handler {f.get('head')} 抛错: {type(e).__name__}: {e}")
        for fn in self.handlers.get("*", ()):
            fn(f)
        return f

    def tick(self, timeout=None, keepalive=True):
        """收一帧（超时 → None）；活跃帧到期顺手发。断线抛 ConnectionError/OSError。"""
        if keepalive and self.heartbeat_secs and time.time() - self.last_tx >= self.heartbeat_secs:
            self.heartbeat()
        return self._read(config.FRAME_TIMEOUT if timeout is None else timeout)

    def run(self, seconds, on_frame=None, reconnect=True, attempts=5):
        """常驻循环：tick + 断线重连。返回统计。"""
        if on_frame:
            self.handlers["*"].append(on_frame)
        deadline = time.time() + seconds
        while time.time() < deadline:
            try:
                self.tick()
            except (ConnectionError, OSError) as e:
                self._say(f"[!] 断线: {type(e).__name__}: {e}")
                self._safe_close()
                if not reconnect:
                    return self.stats()
                self.reconnects += 1
                try:
                    self.ensure_open(attempts=attempts)
                except Exception as e2:  # noqa: BLE001
                    self._say(f"[x] 重连失败: {type(e2).__name__}: {e2}")
                    return self.stats()
                self._say(f"[i] 重连成功（第 {self.reconnects} 次）")
        return self.stats()

    def stats(self):
        return {
            "account": self.account, "char": self.char, "port": self.port,
            "tx": self.tx, "rx": self.rx, "reconnects": self.reconnects,
            "uptime": round(time.time() - self.entered_at, 1) if self.entered_at else 0.0,
            "rx_by_head": dict(self.rx_by_head.most_common()),
        }

    # ---------------- 回调 ----------------
    def on(self, head, fn):
        """按 head 注册回调：`"3D"` / 0x3D / `"*"`（全部）。"""
        key = head if isinstance(head, str) else "%02X" % head
        self.handlers[key].append(fn)
        return self

    # ---------------- 内存标定（可选） ----------------
    def attach_mem(self, pid=None):
        """接上原版 GS 的只读内存 —— **标定器，不是主证据**（ROADMAP §4）。"""
        import walk_probe
        self._mem = walk_probe.Proc(pid or config.GS_PID)
        return self

    def pos(self):
        """自己当前终点坐标（需 attach_mem）。"""
        if not self._mem:
            return None
        slot, ptr, st = _find_self(self._mem, self.char)
        if not ptr:
            return None
        return (self._mem.u16(ptr + config.OBJ["x"]), self._mem.u16(ptr + config.OBJ["y"]), slot, st)

    # ---------------- 日志 ----------------
    def _log(self, direction, f):
        if not self.log_path:
            return
        rec = {"ts": round(time.time(), 3), "dir": direction}
        rec.update({k: v for k, v in f.items() if k != "raw"} if direction == "RX" else f)
        rec["raw"] = f.get("raw") if "raw" in f else None
        try:
            with open(self.log_path, "a", encoding="utf-8") as fh:
                fh.write(json.dumps(rec, ensure_ascii=False) + "\n")
        except OSError:
            pass

    def _say(self, msg):
        print(msg, flush=True)


def bot_c1(head, sub, payload):
    """C1/C2 形帧构造（与 bot_frames.Bot.build 同规则，独立一份避免循环 import）。"""
    body = bytes([head & 0xFF, sub & 0xFF]) + bytes(payload)
    if len(body) + 2 > 0xFF:
        return bytes([0xC2, (len(body) + 3) >> 8, (len(body) + 3) & 0xFF]) + body
    return bytes([0xC1, len(body) + 2]) + body


def _find_self(p, name):
    """在原版 GS 里按名字 + state==3 找自己（walk_probe.find_obj 的薄封装，避开循环 import）。"""
    import walk_probe
    return walk_probe.find_obj(p, name, want_state=3)


# ---------------- CLI ----------------
def main():
    ap = argparse.ArgumentParser(description="常驻会话：登录/选角/进图 + 收帧分发 + 心跳 + 重连")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--password", default=None)
    ap.add_argument("--char", default=None)
    ap.add_argument("--minutes", type=float, default=2.0)
    ap.add_argument("--seconds", type=float, default=None)
    ap.add_argument("--heartbeat", type=float, default=config.HEARTBEAT_SECS)
    ap.add_argument("--no-heartbeat", action="store_true")
    ap.add_argument("--print", dest="show", action="store_true", help="逐帧打印")
    ap.add_argument("--pid", type=int, default=None, help="接上原版 GS 只读内存做坐标标定")
    ap.add_argument("--cleanup", action="store_true", help="结束时清 MEMB_STAT.ConnectStat")
    ap.add_argument("--log", default="bot_session.jsonl")
    a = ap.parse_args()

    seconds = a.seconds if a.seconds is not None else a.minutes * 60.0
    s = Session(a.host, a.port, a.account, a.password, a.char,
                heartbeat=0 if a.no_heartbeat else a.heartbeat, log_name=a.log)
    if a.pid:
        s.attach_mem(a.pid)

    def show(f):
        if a.show:
            print(f"   RX {f['type']} head={f.get('head')} sub={f.get('sub')} "
                  f"len={f['len']:<4} {str(f.get('payload'))[:60]}")

    try:
        info = s.ensure_open()
        print(f"[i] 进图完成: burst={info['burst']} 帧, heads={info['burst_heads']}")
        if s._mem:
            print(f"[i] 坐标: {s.pos()}")
        st = s.run(seconds, on_frame=show)
    finally:
        s.close(cleanup=a.cleanup)
    print("[i] stats:", json.dumps(st, ensure_ascii=False))
    print("[i] 日志:", s.log_path)
    if not a.cleanup:
        print(f"[!] 仍会留下 MEMB_STAT.ConnectStat=1；善后: "
              f"{config.CLEANUP_SQL.format(account=s.account)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
