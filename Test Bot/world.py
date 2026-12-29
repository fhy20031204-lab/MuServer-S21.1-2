# -*- coding: utf-8 -*-
"""P1-2 世界模型（2026-11-05）：把 `downlink` 的事件汇成「我现在在哪、谁在我旁边、我多少血」。

为什么需要它：`downlink.py` 只做「一帧 → 一条事件」；bot 要自走/自愈/对拍，需要的是**跨帧的状态**。
本文件只吃 `downlink.Event`，不碰 socket、不碰内存 —— 所以可以拿日志离线回放。

已接的族（status 见 `downlink.REGISTRY`）：
    0x12 player_appear → 自己 + 其他玩家的槽位/坐标/名字（**原版实测**记录布局）
    0x13 object_appear → 怪物/NPC 批量
    0x3D move_broadcast → 任一对象的坐标/方向更新
    0x37 health_sync    → Life / Shield（DB 已验证）
    0x27 stat_pair      → Mana（DB 已验证）

用法：
    python "Test Bot/world.py" --jsonl "Test Bot/logs/bot_session_p0.jsonl" --me bot1
    python "Test Bot/world.py" --jsonl <file> --me bot1 --events   # 逐条打印状态变化
"""
import argparse
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import downlink as dl  # noqa: E402


class Actor:
    """场上的一个实体（自己 / 玩家 / 怪物）。"""

    __slots__ = ("slot", "kind", "name", "cls", "x", "y", "tx", "ty", "dir", "seen_at", "updates")

    def __init__(self, slot, kind, name=None, cls=None, x=None, y=None, tx=None, ty=None, dir=None):
        self.slot, self.kind, self.name, self.cls = slot, kind, name, cls
        self.x, self.y, self.tx, self.ty, self.dir = x, y, tx, ty, dir
        self.seen_at = None
        self.updates = 0

    def as_dict(self):
        return {"slot": self.slot, "kind": self.kind, "name": self.name, "class": self.cls,
                "x": self.x, "y": self.y, "dir": self.dir, "updates": self.updates}

    def __repr__(self):
        tag = self.name or (f"cls{self.cls}" if self.cls is not None else "?")
        return f"<{self.kind}:{self.slot}:{tag}@({self.x},{self.y})>"


class WorldModel:
    """跨帧状态。**只信 `status=settled` 的字段**（unverified 的进 `unknown_events` 计数）。"""

    def __init__(self, me_name):
        self.me_name = me_name
        self.me = None                     # Actor
        self.actors = {}                   # slot -> Actor（不含自己）
        self.life = None
        self.shield = None
        self.mana = None
        self.stats = None                  # 五维总和（0x55 0x57）
        self.stat_diffs = None             # 五维「装备净加成」差
        self.levelup = None                # 剩余加点
        self.counts = {"frames": 0, "applied": 0, "skipped_unverified": 0, "unknown": 0}
        self.unknown_heads = {}

    #: 族级 status=unverified，但**其中个别字段已证**（见 downlink 的 docstring）：
    #:   0x27 stat_pair 的 `mana` 已用 DB `Character.Mana` 逐值对照 ⇒ 只取这一个字段。
    ALLOWED_UNVERIFIED = {"stat_pair": ("mana",)}

    # ---------------- 应用 ----------------
    def apply(self, ev):
        self.counts["frames"] += 1
        if ev.kind == "unknown" or ev.kind == "unparsed":
            self.counts["unknown"] += 1
            h = ev.as_dict()["head"]
            self.unknown_heads[h] = self.unknown_heads.get(h, 0) + 1
            return False
        if ev.status != dl.SETTLED and ev.kind not in self.ALLOWED_UNVERIFIED:
            self.counts["skipped_unverified"] += 1
            return False
        fn = getattr(self, "_on_" + ev.kind, None)
        if fn is None:
            self.counts["skipped_unverified"] += 1
            return False
        if ev.kind in self.ALLOWED_UNVERIFIED:
            keep = self.ALLOWED_UNVERIFIED[ev.kind]
            fn({k: v for k, v in ev.fields.items() if k in keep})
        else:
            fn(ev.fields)
        self.counts["applied"] += 1
        return True

    def _on_player_appear(self, f):
        for p in f["players"]:
            is_me = (p["name"] == self.me_name)
            if is_me:
                a = self.me or Actor(p["slot"], "me", name=p["name"])
                self.me = a
            else:
                a = self.actors.get(p["slot"]) or Actor(p["slot"], "player", name=p["name"])
                self.actors[p["slot"]] = a
            a.x, a.y, a.tx, a.ty = p["x"], p["y"], p["tx"], p["ty"]
            a.dir = p["pk_dir"] & 0x0F
            a.updates += 1

    def _on_object_appear(self, f):
        for o in f["objects"]:
            a = self.actors.get(o["slot"]) or Actor(o["slot"], "object", cls=o["class"])
            a.cls = o["class"]
            a.x, a.y, a.tx, a.ty = o["x"], o["y"], o["tx"], o["ty"]
            a.dir = o["dir"]
            a.updates += 1
            self.actors[o["slot"]] = a

    def _on_viewport_removal(self, f):
        """0x14：对象离开视野 ⇒ 从模型里删掉（自己不走这条路，删自己说明解析错位，记一笔）。"""
        for slot in f.get("slots", ()):
            if self.me and slot == self.me.slot:
                self.counts["self_removal_anomaly"] = self.counts.get("self_removal_anomaly", 0) + 1
                continue
            self.actors.pop(slot, None)

    def _on_move_broadcast(self, f):
        slot = f["slot"]
        if self.me and slot == self.me.slot:
            a = self.me
        else:
            a = self.actors.get(slot) or Actor(slot, "unknown_obj")
            self.actors[slot] = a
        a.x, a.y, a.dir = f["x"], f["y"], f["dir"]
        a.updates += 1

    def _on_health_sync(self, f):
        self.life, self.shield = f["life"], f["shield"]

    def _on_stat_pair(self, f):
        self.mana = f["mana"]

    def _on_equip_notify(self, f):
        """0x55 0x57（52B 重算通知）：五维 sum/diff + 剩余加点 + 五维总和。"""
        if f.get("sub_kind") != "recalc":
            return
        self.stats = [s["sum"] for s in f["stats"]]
        self.stat_diffs = [s["diff"] for s in f["stats"]]
        self.levelup = f["levelup"]

    # ---------------- 查询 ----------------
    def nearest(self, kind=None, limit=3):
        if not self.me or self.me.x is None:
            return []
        out = []
        for a in self.actors.values():
            if kind and a.kind != kind:
                continue
            if a.x is None:
                continue
            out.append((((a.x - self.me.x) ** 2 + (a.y - self.me.y) ** 2) ** 0.5, a))
        out.sort(key=lambda t: t[0])
        return out[:limit]

    def snapshot(self):
        return {"me": self.me.as_dict() if self.me else None,
                "life": self.life, "shield": self.shield, "mana": self.mana,
                "stats": self.stats, "stat_diffs": self.stat_diffs, "levelup": self.levelup,
                "actors": {str(k): v.as_dict() for k, v in sorted(self.actors.items())},
                "counts": dict(self.counts),
                "unknown_heads": dict(sorted(self.unknown_heads.items(), key=lambda kv: -kv[1])[:12])}


def replay_jsonl(path, me_name, on_frame=None):
    """离线回放会话日志（RX 记录里的 raw）→ WorldModel。"""
    w = WorldModel(me_name)
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            r = json.loads(line)
            if r.get("dir") != "RX" or not r.get("raw"):
                continue
            ev = dl.decode_frame(bytes.fromhex(r["raw"]))
            changed = w.apply(ev)
            if on_frame and changed:
                on_frame(ev, w)
    return w


def main():
    ap = argparse.ArgumentParser(description="世界模型：从日志回放事件，输出自身/周围/血量")
    ap.add_argument("--jsonl", required=True)
    ap.add_argument("--me", default="bot1")
    ap.add_argument("--events", action="store_true", help="逐条打印状态变化")
    ap.add_argument("--out", default=None, help="把最终快照写到该 JSON")
    a = ap.parse_args()

    def show(ev, w):
        print(f"  {ev.as_dict()['head']} {ev.kind:16s} -> me={w.me} life={w.life} shield={w.shield} mana={w.mana}")

    w = replay_jsonl(a.jsonl, a.me, on_frame=show if a.events else None)
    snap = w.snapshot()
    print(json.dumps(snap, ensure_ascii=False, indent=1)[:2000])
    if a.me and w.me:
        print(f"[i] 自身: slot={w.me.slot} ({w.me.x},{w.me.y}) life={w.life} shield={w.shield} mana={w.mana}")
        near = w.nearest(limit=5)
        print("[i] 最近的 5 个:", [(round(d, 1), repr(a)) for d, a in near])
    if a.out:
        with open(a.out, "w", encoding="utf-8") as f:
            json.dump(snap, f, ensure_ascii=False, indent=1)
        print("[i] 落盘:", a.out)
    return 0


if __name__ == "__main__":
    sys.exit(main())