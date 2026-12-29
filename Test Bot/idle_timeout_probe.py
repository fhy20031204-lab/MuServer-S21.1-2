# -*- coding: utf-8 -*-
"""静默踢线阈值实测（P0-3，2026-11-05）—— keepalive 周期该定多少，靠数据不靠猜。

两段实验，各占一条独立连接（原版 accept 按源 IP 有时间窗，两段之间必须冷却）：

  A 静默段：进图后**一帧不发**，只 recv，计到服务端断开为止（上限 --max 秒）。
            服务端在读超时里主动 close ⇒ 得到「静默容忍上限」。
  B 心跳段：进图后每 --hb 秒发一帧 `0x0E`（golden 的 heartbeat wire），跑 --keepalive 秒。
            B 全程不掉 ⇒ 「心跳即保活」成立；A 的上限直接就是心跳周期上界。

判据只用 wire（不读内存）：
  - 断开 = ConnectionError / OSError；
  - 心跳被受理 = 收到 `C1 03 0E`（0x0E 处理器回执，条件 state ∈ {2,3}，见总册 §6.3）。

用法（仓库根执行）:
    python "Test Bot/idle_timeout_probe.py"                  # 默认 A≤180s / B 120s / 冷却 25s
    python "Test Bot/idle_timeout_probe.py" --max 60 --keepalive 60
    python "Test Bot/idle_timeout_probe.py" --phase idle      # 只跑静默段
产物: evidence/idle_timeout_<日期>.json
"""
import argparse
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import bot_session as bs  # noqa: E402
import config  # noqa: E402


def phase_idle(sess, max_seconds, poll=1.0):
    """A 段：一字不发，测到断开。返回 {closed_at, elapsed, frames}。"""
    t0 = time.time()
    frames = []
    while time.time() - t0 < max_seconds:
        try:
            fr = sess._read(poll)
        except (ConnectionError, OSError) as e:
            return {"closed": True, "elapsed": round(time.time() - t0, 2),
                    "error": f"{type(e).__name__}: {e}",
                    "frames": frames[-8:], "frame_count": len(frames)}
        if fr is not None:
            frames.append({k: fr[k] for k in ("head", "sub", "len") if k in fr})
    return {"closed": False, "elapsed": round(time.time() - t0, 2),
            "note": f"静默 {max_seconds}s 仍未断开 ⇒ 上限 ≥ {max_seconds}s",
            "frames": frames[-8:], "frame_count": len(frames)}


def phase_heartbeat(sess, keepalive_seconds, hb, poll=0.4):
    """B 段：按 hb 周期发 0x0E，看是否掉线、是否收到 `C1 03 0E` 回执。"""
    t0 = time.time()
    beats = 0
    acks = 0
    last = 0.0
    while time.time() - t0 < keepalive_seconds:
        if time.time() - last >= hb:
            try:
                sess.heartbeat()
            except (ConnectionError, OSError) as e:
                return {"closed": True, "beat_at": round(time.time() - t0, 1),
                        "error": f"{type(e).__name__}: {e}", "beats": beats, "acks": acks}
            beats += 1
            last = time.time()
        try:
            fr = sess._read(poll)
        except (ConnectionError, OSError) as e:
            return {"closed": True, "beat_at": round(time.time() - t0, 1),
                    "error": f"{type(e).__name__}: {e}", "beats": beats, "acks": acks}
        if fr and fr.get("head") == "0E":
            acks += 1
    return {"closed": False, "elapsed": round(time.time() - t0, 1), "beats": beats, "acks": acks}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--password", default=None)
    ap.add_argument("--char", default=None)
    ap.add_argument("--max", type=float, default=180.0, help="A 段静默上限（秒）")
    ap.add_argument("--keepalive", type=float, default=120.0, help="B 段心跳时长（秒）")
    ap.add_argument("--hb", type=float, default=20.0, help="B 段心跳周期（秒）")
    ap.add_argument("--cooldown", type=float, default=config.ACCEPT_COOLDOWN,
                    help="两段之间的冷却（原版 accept 时间窗）")
    ap.add_argument("--phase", choices=["both", "idle", "hb"], default="both")
    a = ap.parse_args()

    out = {"probe": "静默踢线阈值 + 心跳保活", "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "endpoint": f"{a.host}:{a.port}", "account": a.account,
           "params": {"idle_max": a.max, "keepalive": a.keepalive, "hb": a.hb}}

    def one(label):
        s = bs.Session(a.host, a.port, a.account, a.password, a.char,
                       log_name=f"idle_probe_{label}.jsonl", heartbeat=0)
        info = s.ensure_open()
        print(f"[i] {label}: 进图完成 burst={info['burst']} 帧", flush=True)
        return s

    try:
        if a.phase in ("both", "idle"):
            s = one("idle")
            try:
                out["phase_idle"] = phase_idle(s, a.max)
            finally:
                s.close()
            print("[i] A 静默:", json.dumps(out["phase_idle"], ensure_ascii=False), flush=True)
            if a.phase == "both":
                print(f"[i] 冷却 {a.cooldown:.0f}s ...", flush=True)
                time.sleep(a.cooldown)

        if a.phase in ("both", "hb"):
            s = one("hb")
            try:
                out["phase_heartbeat"] = phase_heartbeat(s, a.keepalive, a.hb)
            finally:
                s.close()
            print("[i] B 心跳:", json.dumps(out["phase_heartbeat"], ensure_ascii=False), flush=True)
    finally:
        pass

    # ---- 结论 ----
    idle = out.get("phase_idle", {})
    hb = out.get("phase_heartbeat", {})
    verdict = {}
    if idle:
        verdict["idle_tolerated"] = idle.get("elapsed")
        verdict["idle_closed_by_server"] = idle.get("closed")
    if hb:
        verdict["keepalive_survived"] = not hb.get("closed")
        verdict["keepalive_ack_seen"] = hb.get("acks", 0) > 0
    if hb and not hb.get("closed"):
        # 保活成立 ⇒ 心跳周期取「静默上限」的 1/3 以内最稳
        verdict["heartbeat_suggested"] = round(min(a.hb, max(5.0, a.max / 3.0)), 1)
    out["verdict"] = verdict
    print("[i] 结论:", json.dumps(verdict, ensure_ascii=False), flush=True)

    path = config.evidence_path("idle_timeout_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account=a.account)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
