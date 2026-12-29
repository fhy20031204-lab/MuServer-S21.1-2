# -*- coding: utf-8 -*-
"""帧级 golden 采集：固定输入 → 原版 GS 回帧，落 JSON 供重写侧对拍。

用法（在仓库根执行）:
    python "Test Bot/golden_capture.py"
    python "Test Bot/golden_capture.py" --out "Test Bot/docs/evidence/gs-frame-golden/golden_gs.json"
"""
import argparse, json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from bot_frames import Bot  # noqa: E402

# 固定输入序列（确定性：不含随机数、不含时间）
CASES = [
    {"id": "heartbeat", "head": 0x0E, "sub": 0x00, "payload": bytes(10)},
    {"id": "charlist",  "head": 0x01, "sub": 0x02, "payload": b""},
    {"id": "walk_130_126", "head": 0x10, "sub": 0x00,
     "payload": bytes([130, 0x00, 126, 0x00, 0x00, 0x00])},
]


def quiet_drain(bot, max_seconds=6.0, quiet=1.2):
    """收到“静默”为止：要么超时，要么连续 quiet 秒无帧。"""
    frames, deadline = [], time.time() + max_seconds
    last = time.time()
    while time.time() < deadline:
        f = bot.recv_frame(timeout=0.5)
        if f is None:
            if time.time() - last >= quiet:
                break
            continue
        frames.append(f)
        last = time.time()
    return frames


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(HERE, "docs", "evidence",
                                                  "gs-frame-golden", "golden_gs.json"))
    ap.add_argument("--account", default="robot")
    ap.add_argument("--char", default="bot1")
    a = ap.parse_args()

    b = Bot(account=a.account, char=a.char).connect()
    result = {
        "meta": {
            "server": "original MUPAK 21.1.2 (GameServer 55901)",
            "account": a.account, "character": a.char,
            "captured_at": time.strftime("%Y-%m-%dT%H:%M:%S"),
            "note": "input frames are deterministic; replies include unstable bits "
                    "(timestamp/counter) to be normalized by the consumer",
        },
        "pre_frames": [],
        "cases": [],
    }
    try:
        result["pre_frames"] = quiet_drain(b, max_seconds=8.0)
        for c in CASES:
            sent = b.send_frame(c["head"], c["sub"], c["payload"])
            replies = quiet_drain(b, max_seconds=5.0, quiet=1.5)
            result["cases"].append({
                "id": c["id"],
                "request": {"head": f"{c['head']:02X}", "sub": f"{c['sub']:02X}",
                            "wire": sent.hex(" ")},
                "replies": replies,
            })
            print(f"[{c['id']}] TX {sent.hex(' ')}  RX {len(replies)} 帧", flush=True)
    finally:
        b.close()

    out = os.path.abspath(a.out)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(result, f, ensure_ascii=False, indent=1)
    print("golden ->", out, flush=True)


if __name__ == "__main__":
    main()
