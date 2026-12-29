# -*- coding: utf-8 -*-
"""P1-1 下行解码注册表（2026-11-05）：把「分帧 + hex」升级成「有字段的事件」。

设计口径（ROADMAP §4）：
  - **wire 是主证据**：本站只用原始帧字节推字段；内存只用来做对照标定，不参与推断。
  - **未知 head 一律进 unknown 桶并计数**，绝不抛异常 —— 解析器必须能在真机流里长期活着。
  - **status 分级**：`settled` = 已定案（有伪码/活体双证）；`unverified` = 有样本但字段语义未证。
    未证的东西不许下游当定论用（要么只记录 raw，要么显式标 unverified）。

用法（仓库根执行）:
    python "Test Bot/downlink.py" --golden                 # 解 golden 的 122 帧
    python "Test Bot/downlink.py" --jsonl logs/bot_session_p0.jsonl
    python "Test Bot/downlink.py" --jsonl <file> --unknown  # 只看未解族
"""
import argparse
import collections
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

SETTLED = "settled"
UNVERIFIED = "unverified"

#: 无 sub 族（第 3 字节即 payload 首字节）——与 `bot_session.NO_SUB_HEADS` 同一批，见那里的依据
NO_SUB_HEADS = frozenset({0x3D, 0x10, 0x0E, 0x42, 0x32, 0xA2, 0x00})


def _u16be(b, i):
    return (b[i] << 8) | b[i + 1] if i + 1 < len(b) else None


# ---------------- 各族解析器 ----------------
#: 签名：payload(bytes) -> dict。返回 None ⇒ 视为该族未解（进 unknown，保留 raw）。


def p_move_broadcast(p):
    """0x3D 移动广播（**无 sub**）：`slot_be(2) X Y dir<<4` —— 总册 §11.3 定案 + 70 条活体。

    dir<<4 的高 4 位是方向（0..7），低 4 位在原版里恒 0（保留）。
    """
    if len(p) < 5:
        return None
    return {"slot": _u16be(p, 0), "x": p[2], "y": p[3],
            "dir": p[4] >> 4, "dir_low": p[4] & 0x0F}


def p_live_ack(p):
    """0x0E 活跃回执：`C1 03 0E`（内码 0x0E 的固定回帧）。"""
    return {"ack": True}


def p_heartbeat_echo(p):
    """0x10：服务端不主动下发；本族只在「自己发出去的帧」里出现（留作日志可读）。"""
    return {"heartbeat": True, "payload_len": len(p)}


def p_viewport_removal(p):
    """0x14 **对象移除**（**settled**，2026-11-05 订正 —— 以前把它当「伤害帧」是误读）。

    帧形（`C1 <len> 14 <count> <idxHi idxLo>×count`，槽号**大端**，每条约 2B）：
    - `count = 1` 就是单条形态 `C1 06 14 01 <hi> <lo>`；
    - 依据：重写 `Viewport.BuildRemovalFrame` 的注释 —— 原版 S12 `gObjViewportListProtocolDestroy`
      的 `pCount.h.headcode = 0x14`（**双锚**），且 `BuildDestroyFrame` = 本条 count=1。

    历史样本因此全部对上：`c1 06 14 01 00 28` = 移除槽 40（流浪商人消失）、
    `c1 06 14 01 01 2c` = 移除槽 300。**与伤害/HP 无关**。
    """
    slots = [(p[i] << 8) | p[i + 1] for i in range(0, len(p) - 1, 2)]
    return {"_status": SETTLED, "slots": slots}


def p_notice(p):
    """0x01 文本/公告（**未证**首 2 字节）：实测 `C1 2B 01 00 28 'Welcome to the server…'`。

    观察：文本前有 2 字节，第 1 字节恒 0x00，第 2 字节是 0x28/0x00 —— 疑为 slot 或类型，未证。
    """
    head2 = list(p[:2])
    text = bytes(p[2:]).split(b"\x00")[0]
    try:
        t = text.decode("latin-1")
    except Exception:  # noqa: BLE001
        t = ""
    return {"prefix2": head2, "text": t}


def p_map_text(p):
    """0x0D 地图/服务器文本（**未证**）：实测 31/34B，尾部是 `Welcome to Server` / `MUDevs S21…`。"""
    idx = next((i for i, ch in enumerate(bytes(p)) if 32 <= ch < 127), None)
    body = bytes(p[idx:]).split(b"\x00")[0] if idx is not None else b""
    try:
        t = body.decode("latin-1")
    except Exception:  # noqa: BLE001
        t = ""
    return {"text_at": idx, "text": t}


def p_health_sync(p):
    """0x37 **Life/Shield 同步** 24B（**settled**，收件人 = 受影响对象自己）。

    布局（重写侧 `SkillSendProtocol.BuildHealthSync` 复刻原版 `sub_1402C2B10:L34-48`）：
        [0..3] 头（`C1 18 37` + sub FE/FF）
        [4..7]  Life（int32 LE）
        [8]     0
        [12..15] Shield（int32 LE）
        [16..19] Life 再一份
        [20..23] Shield 再一份

    ★ 2026-11-05 **DB 交叉验证**：bot1 的 `Character.Life=66714 / Shield=164187`，
    与活体帧 `c1 18 37 fe 9a 04 01 00 00 47 5d 3a 00 00 00 00 9a 04 01 00 00 00 00 00`
    解出的 (66714, 164187) **逐值相同** ⇒ 这条是「不用读内存也能看血量」的入口。
    `[9..11]` 原版会写非零值（重写侧恒 0），语义未证 ⇒ 只记录不解释。
    """
    if len(p) < 20:
        return None
    import struct
    # payload 从帧[4] 起（head+sub 已由 split_payload 剥掉）⇒ 重写文档里的 [4..7] 就是 p[0..3]
    return {"life": struct.unpack_from("<i", p, 0)[0],
            "shield": struct.unpack_from("<i", p, 8)[0],
            "life2": struct.unpack_from("<i", p, 12)[0] if len(p) >= 16 else None,
            "shield2": struct.unpack_from("<i", p, 16)[0] if len(p) >= 20 else None,
            "gap_frame9_11": list(p[5:8])}


def p_stat_pair(p):
    """0x27（**unverified**）：16B，`Mana` 已用 DB 证实，其余字段未证。

    实测 `c1 10 27 fe fd e8 00 00 8e 04 01 00 00 00 00 00`
    ⇒ payload = `fd e8 00 00 | 8e 04 01 00 | 00 00 00 00`：
        [0..3] 0x0000E8FD = 59645 —— 语义未证
        [4..7] 0x0001048E = **66702 = bot1 的 Mana**（DB `Character.Mana` 对照，逐值相同）
        [8..11] 另一变体里出现过 0x8F3C = 36668（也与对象 `obj+0x140` 相同）—— 未证
    """
    if len(p) < 12:
        return None
    import struct
    return {"u32_at0": struct.unpack_from("<I", p, 0)[0],
            "mana": struct.unpack_from("<I", p, 4)[0],
            "u32_at8": struct.unpack_from("<I", p, 8)[0],
            "u16_0": struct.unpack_from("<H", p, 0)[0],
            "u16_2": struct.unpack_from("<H", p, 2)[0]}


def p_coord_pair(p):
    """0x79 / 0xD2 / 0x59 等「坐标对」族（**unverified**）：只提可读的 u16 对。

    样本：`c1 0e 79 03 01 00 00 00 01 00 00 00 00 00`、`c1 0a d2 0c 00 02 db 07 06 00`。
    """
    import struct
    out = {"u16": [struct.unpack_from("<H", p, i)[0] for i in range(1, len(p) - 1, 2)][:6]}
    return out


def p_player_appear(p):
    """0x12 玩家出现（**settled**，`C2 len 12 <count>` + count×68B）。

    记录布局（**原版实测**，两个角色各一条样本）：
        [0..1] 槽号（高字节 bit7 = state==1 标记，取槽号时要 &0x7F）
        [2][3] X / Y
        [4..23] 装备/外观影子块（20B）
        [24..31] 角色名 8B（NUL 补齐）
        [32][33] 未证（bot1 样本恒 `AB FC`）
        [34][35] TX / TY
        [36] PK | Dir<<4（未证哪个是哪个）
    ⚠ **与重写侧不同**：`Viewport.WritePlayerAppearRecord` 把名字写在 [26..33]（本机实测原版在 24..31），
    两处总长都是 30B 所以帧长度对得上、测试抓不到 —— 已在 ROADMAP §12 登记为该查的重写差异。
    """
    out = []
    for i in range(0, len(p) - 67, 68):
        r = p[i:i + 68]
        name = bytes(r[24:32]).split(b"\x00")[0]
        out.append({"slot": ((r[0] & 0x7F) << 8) | r[1],
                    "state1": bool(r[0] & 0x80),
                    "x": r[2], "y": r[3],
                    "name": name.decode("latin-1", "replace"),
                    "tx": r[34], "ty": r[35],
                    "pk_dir": r[36]})
    return {"count": len(out), "players": out} if out else None


def p_object_appear(p):
    """0x13 对象出现（**settled**，`C2 len 13 <count>` + count×28B）：怪物/NPC 批量。

    记录布局（原版实测 4 条，槽 0x30/0x28/0x36/0x29，坐标均落在 Lorencia 一带）：
        [0..1] 槽号（BE，bit7 同 0x12 的 state 标记）
        [2..3] 类号（BE；249 = 流浪商人这一档的 NPC）
        [4] X  [5] Y  [6] TX  [7] TY  [8] dir<<4|低4位
        [9..27] 数值尾巴（样本里出现 `02 00 00 00 / 0A 00 00 00 / 0A 00 00 00` 之类的 u32 三元组，未证）
    """
    out = []
    for i in range(0, len(p) - 27, 28):
        r = p[i:i + 28]
        out.append({"slot": ((r[0] & 0x7F) << 8) | r[1],
                    "class": (r[2] << 8) | r[3],
                    "x": r[4], "y": r[5], "tx": r[6], "ty": r[7],
                    "dir": r[8] >> 4, "dir_low": r[8] & 0x0F,
                    "tail": bytes(r[9:28]).hex(" ")})
    return {"count": len(out), "objects": out} if out else None


def p_subcode_value(p):
    """0x0F：`C1 04 0F <sub>`，sub 见过 0x03/0x07/0x10/0x16/0x20/0x21/0x22/0x23/0x25。

    ⚠ 语义未证（疑为按事件类型的通知/计数）；只把 sub 提出来。
    """
    return {"sub": p[0] if p else None}


def p_equip_notify(p, sub=None):
    """0x55 族（**按 sub + 长度分派**）：角色属性/统计推送。

    - `sub 0x57` + **52B**（`C1 34 55 57`）= **重算通知帧**（**settled**，DB 逐值对照）：
          [4..23] 五维 5 组 (sum u16, diff i16)；[24..27] 未建模；[28..31] 剩余加点 i32；
          [32..51] 五维 5 个 i32 总和。
          布局 = 重写 `CharacterRecalc.BuildRecalcNotifyFrame`（原版 `sub_1404018B0` 尾部）。
    - `sub 0x56` + **251B**：同五维 i32 总和出现在 [12..31]（DB 对照吻合），其余布局未解。
    - `sub 0x62` + **140B**：疑为选角/统计块（重写文档称 [120..139] 为五维 u32），未证。
    - `sub 0x94` + **12B**：两个 u32（样本 `20/20` 与 `1686/3353`），语义未证。
    - `0x55 0x55`（15B）/`55 90`（6B）等：只记 sub + len。
    """
    import struct
    body = p or b""
    if sub == 0x57 and len(body) >= 48:
        pairs = [(struct.unpack_from("<H", body, 4 * i)[0],
                  struct.unpack_from("<h", body, 4 * i + 2)[0]) for i in range(5)]
        return {"_status": SETTLED, "sub_kind": "recalc",
                "stats": [{"sum": s, "diff": d} for s, d in pairs],
                "levelup": struct.unpack_from("<i", body, 24)[0],
                "totals": [struct.unpack_from("<i", body, 28 + 4 * i)[0] for i in range(5)]}
    if sub == 0x56 and len(body) >= 30:
        return {"_status": UNVERIFIED, "sub_kind": "info251",
                "totals_at_8": [struct.unpack_from("<i", body, 8 + 4 * i)[0] for i in range(5)],
                "len": len(body)}
    if sub == 0x62 and len(body) >= 4:
        tail = [struct.unpack_from("<I", body, len(body) - 20 + 4 * i)[0] for i in range(5)] \
            if len(body) >= 20 else None
        return {"_status": UNVERIFIED, "sub_kind": "block140", "tail5": tail, "len": len(body)}
    if sub == 0x94 and len(body) >= 8:
        return {"_status": UNVERIFIED, "sub_kind": "misc94",
                "u32": [struct.unpack_from("<I", body, 0)[0], struct.unpack_from("<I", body, 4)[0]]}
    return {"_status": UNVERIFIED, "sub_kind": "raw", "sub": sub, "len": len(body)}


#: 需要 sub 一起参与判定的族（解析器签名 `fn(payload, sub)`）
SUB_AWARE = {0x55}


#: head → (kind, status, parser)
REGISTRY = {
    0x3D: ("move_broadcast", SETTLED, p_move_broadcast),
    0x37: ("health_sync", SETTLED, p_health_sync),      # HP/SD 同步（24B，收件人=自己）
    0x0E: ("live_ack", SETTLED, p_live_ack),
    0x10: ("heartbeat", SETTLED, p_heartbeat_echo),
    0x14: ("viewport_removal", SETTLED, p_viewport_removal),
    0x01: ("notice", UNVERIFIED, p_notice),
    0x0D: ("map_text", UNVERIFIED, p_map_text),
    0x0F: ("subcode", UNVERIFIED, p_subcode_value),
    0x12: ("player_appear", SETTLED, p_player_appear),
    0x13: ("object_appear", SETTLED, p_object_appear),
    0x27: ("stat_pair", UNVERIFIED, p_stat_pair),
    0x55: ("equip_notify", UNVERIFIED, p_equip_notify),
    0x59: ("coord_pair_59", UNVERIFIED, p_coord_pair),
    0x79: ("coord_pair_79", UNVERIFIED, p_coord_pair),
    0xD2: ("coord_pair_d2", UNVERIFIED, p_coord_pair),
}


class Event:
    """一条下行事件。`status=unverified` 的字段不许当定论用。"""

    __slots__ = ("head", "kind", "status", "fields", "raw")

    def __init__(self, head, kind, status, fields, raw):
        self.head, self.kind, self.status, self.fields, self.raw = head, kind, status, fields, raw

    def as_dict(self):
        return {"head": "%02X" % self.head if self.head is not None else None,
                "kind": self.kind, "status": self.status, "fields": self.fields,
                "raw": self.raw.hex(" ")}

    def __repr__(self):
        return f"<{self.kind} {self.fields}>"


def split_payload(head, body):
    """按族剥 sub：无 sub 族整段是 payload；其余第 1 字节是 sub。"""
    if head is None:
        return None, body
    if head in NO_SUB_HEADS:
        return None, body
    return (body[0] if body else None), body[1:]


def decode_frame(frame):
    """C1 形明文 → Event（未知族返回 kind='unknown'，fields={raw_len}）。"""
    if len(frame) < 3:
        return Event(None, "unknown", UNVERIFIED, {"short": len(frame)}, frame)
    typ = frame[0]
    if typ == 0xC1:
        head, body = frame[2], frame[3:]          # len==3（如 `C1 03 0E`）⇒ body 空，正常进注册表
    elif typ in (0xC2, 0xC4):
        head = frame[3] if len(frame) > 3 else None
        body = frame[4:] if len(frame) > 4 else b""
    else:
        return Event(None, "unknown", UNVERIFIED, {"type": "%02X" % typ}, frame)

    sub, payload = split_payload(head, body)
    entry = REGISTRY.get(head)
    if not entry:
        return Event(head, "unknown", UNVERIFIED, {"sub": sub, "len": len(payload)}, frame)
    kind, status, fn = entry
    # 带的族（0x55）用 sub；无 sub 族 sub 为 None
    try:
        fields = fn(payload, sub) if head in SUB_AWARE else fn(payload)
    except Exception as e:  # noqa: BLE001  解析器不许把流打死
        return Event(head, "unparsed", UNVERIFIED,
                     {"error": f"{type(e).__name__}: {e}", "sub": sub, "len": len(payload)}, frame)
    if fields is None:
        return Event(head, "unparsed", UNVERIFIED, {"sub": sub, "len": len(payload)}, frame)
    # 解析器可逐条改判 status（例：0x55 里只有 52B 重算帧是 settled）
    status = fields.pop("_status", status) if isinstance(fields, dict) else status
    if sub is not None:
        fields = dict(fields, sub=sub)
    return Event(head, kind, status, fields, frame)


def decode_jsonl(path, only_unknown=False):
    """解会话日志（`logs/bot_session*.jsonl` 的 RX 记录，含 `raw`）。"""
    out, stats = [], collections.Counter()
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            r = json.loads(line)
            if r.get("dir") != "RX":
                continue
            raw = r.get("raw")
            if not raw:
                continue
            fr = bytes.fromhex(raw)
            ev = decode_frame(fr)
            stats[(ev.status, ev.kind)] += 1
            if only_unknown and ev.kind != "unknown":
                continue
            out.append(ev)
    return out, stats


def decode_golden(path):
    """解 golden 的 122 帧（存的是 head/sub/payload 三件套，没有整帧 → 先拼回来）。"""
    with open(path, encoding="utf-8") as f:
        golden = json.load(f)
    out, stats = [], collections.Counter()
    for fr in golden["pre_frames"]:
        if not isinstance(fr, dict) or fr.get("head") in (None, "--"):
            continue
        head = int(fr["head"], 16)
        pl = bytes.fromhex(fr["payload"]) if fr["payload"] else b""
        if head in NO_SUB_HEADS:
            body = pl
        else:
            body = bytes([int(fr["sub"], 16)]) + pl
        n = len(body) + 3
        if n > 0xFF:
            frame = bytes([0xC2, n >> 8, n & 0xFF, head]) + body
        else:
            frame = bytes([0xC1, n, head]) + body
        ev = decode_frame(frame)
        stats[(ev.status, ev.kind)] += 1
        out.append(ev)
    return out, stats


def _print(events, stats, limit=12, title=""):
    print(f"=== {title}：{len(events)} 帧 ===")
    for ev in events[:limit]:
        print("  ", ev.as_dict()["head"], ev.kind, ev.status,
              json.dumps(ev.fields, ensure_ascii=False, default=str)[:110])
    print("--- status/kind 统计 ---")
    for (status, kind), n in stats.most_common():
        print(f"   {status:11s} {kind:16s} {n}")
    total = sum(stats.values())
    if total:
        settled = sum(n for (s, k), n in stats.items() if s == SETTLED and k not in ("unknown", "unparsed"))
        named = sum(n for (s, k), n in stats.items() if s == UNVERIFIED and k not in ("unknown", "unparsed"))
        unknown = sum(n for (s, k), n in stats.items() if k in ("unknown", "unparsed"))
        print(f"--- 定案 {settled} + 半解(有形状无语义) {named} + 未知 {unknown} / {total}"
              f"  -> 字段可用率 {100 * settled / total:.1f}%")


def main():
    ap = argparse.ArgumentParser(description="下行解码：head → 字段事件（未知进桶，不抛异常）")
    ap.add_argument("--golden", action="store_true", help="解 docs/evidence/gs-frame-golden/golden_gs.json")
    ap.add_argument("--jsonl", default=None, help="解会话日志的 RX 记录")
    ap.add_argument("--unknown", action="store_true", help="只打印未知族")
    ap.add_argument("--limit", type=int, default=12)
    a = ap.parse_args()

    if a.golden:
        path = os.path.join(HERE, "docs", "evidence", "gs-frame-golden", "golden_gs.json")
        ev, st = decode_golden(path)
        _print(ev, st, a.limit, "golden 122 帧")
    if a.jsonl:
        ev, st = decode_jsonl(a.jsonl, only_unknown=a.unknown)
        _print(ev, st, a.limit, os.path.basename(a.jsonl))
    if not a.golden and not a.jsonl:
        ap.print_help()
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())