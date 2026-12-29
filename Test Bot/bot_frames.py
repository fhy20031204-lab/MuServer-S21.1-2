# -*- coding: utf-8 -*-
"""帧级 API + 场景脚本（GS 版对拍台架的取帧端）

在 mu_client_bot 之上补两层：
  1) 帧级 API：send_frame(head, sub, payload) / recv_frame() -> dict / drain()
  2) 场景脚本：walk / attack / action / pickup ...（先做 walk，其余占位）
所有收发都落 JSONL（logs/bot_frames.jsonl），供重写侧逐字节对拍。

⚠ walk() 当前发的是 wire 0x10 = 内码 0x0E 心跳，不是走路。
   走路真身 = wire 0xA2 → 内码 0xD7（AntiHack::MapMoveDistance），载荷编码待取证。
   见 docs/GS客户端链路_总册_20261102.md §5.2 与
   S21-GameServer/docs/L6采集_2026-10-17.md §11.2。

用法（在仓库根执行）：
    python "Test Bot/bot_frames.py" --scenario walk --x 130 --y 130
    python "Test Bot/bot_frames.py" --scenario raw --head 0x10 --sub 0x00 --payload 82 00 82 00 00 00
"""
import argparse, json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mu_client_bot as bot  # noqa: E402

HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
LOG_DIR = os.path.join(HERE, "logs")
LOG = os.path.join(LOG_DIR, "bot_frames.jsonl")


def _rec(obj):
    os.makedirs(LOG_DIR, exist_ok=True)
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps(obj, ensure_ascii=False) + "\n")


class Bot:
    def __init__(self, host="192.168.200.100", port=55901, account="robot", password="1111",
                 char="bot1", server_id=20, cs_host="192.168.200.100", cs_port=44405, hwid=HWID):
        self.host, self.port = host, port
        self.account, self.password, self.char = account, password, char
        self.server_id, self.cs = server_id, (cs_host, cs_port)
        self.hwid = hwid
        self.gc = None
        self.tx = 0
        self.rx = 0

    # ---------- 生命周期 ----------
    def connect(self):
        try:
            addr, port = bot.cs_select_server(self.server_id, self.cs[0], self.cs[1], self.hwid)
            _rec({"ts": time.time(), "dir": "cs", "addr": addr, "port": port})
        except Exception as e:                      # CS 抽风不影响对拍：直接连 GS
            _rec({"ts": time.time(), "dir": "cs_skip", "err": f"{type(e).__name__}: {e}"})
        self.gc = bot.GsClient(self.host, self.port)
        greet = self.gc.read_frame(3)
        self._record("RX", greet)
        self.gc.login(self.account, self.password, self.hwid)
        self.gc.select_char(self.char)
        return self

    def close(self):
        if self.gc:
            self.gc.close()

    # ---------- 帧级 API ----------
    @staticmethod
    def build(head, sub, payload=b""):
        body = bytes([head & 0xFF, sub & 0xFF]) + bytes(payload)
        if len(body) + 2 > 0xFF:
            return bytes([0xC2, (len(body) + 3) >> 8, (len(body) + 3) & 0xFF]) + body
        return bytes([0xC1, len(body) + 2]) + body

    def send_frame(self, head, sub, payload=b""):
        frame = self.build(head, sub, payload)
        self.gc.send_plain(frame)
        self.tx += 1
        self._record("TX", frame)
        return frame

    def send_raw(self, head, data=b""):
        """**无 sub** 的帧：`C1 len <head> <data...>`。

        走路（0xA2）、位移/弹回（0x10）都是这种形状 —— 它们的字节 3 是 X，
        多塞一个 sub 会把 X 顶到字节 4，服务端按字节 3 取 X 就会判成
        “Map Move Distance over config tiles”（2026-11-04 实测日志）。
        """
        body = bytes([head & 0xFF]) + bytes(data)
        if len(body) + 2 > 0xFF:
            frame = bytes([0xC2, (len(body) + 3) >> 8, (len(body) + 3) & 0xFF]) + body
        else:
            frame = bytes([0xC1, len(body) + 2]) + body
        self.gc.send_plain(frame)
        self.tx += 1
        self._record("TX", frame)
        return frame

    def read_frame_robust(self, timeout=3):
        """带错位自愈的读帧：头不合法就丢一个字节继续找。"""
        gc = self.gc
        deadline = time.time() + timeout
        resync = 0
        while True:
            while len(gc.buf) < 3:
                if not gc._recv(max(0.1, deadline - time.time())):
                    if time.time() >= deadline:
                        raise TimeoutError("read timeout")
            probe = bot.outer_decode(bytes(gc.buf[:3]))
            typ = probe[0]
            if typ in (0xC1, 0xC3):
                need = probe[1]
                valid = 3 <= need <= 0xFF
            elif typ in (0xC2, 0xC4):
                need = (probe[1] << 8) | probe[2]
                valid = 4 <= need <= 0x4000
            else:
                valid = False
            if not valid:
                del gc.buf[:1]
                resync += 1
                continue
            while len(gc.buf) < need:
                if not gc._recv(max(0.1, deadline - time.time())):
                    raise TimeoutError("need %d got %d" % (need, len(gc.buf)))
            wire = bytes(gc.buf[:need])
            del gc.buf[:need]
            plain = bot.outer_decode(wire)
            if plain[0] in (0xC3, 0xC4):
                payload = bot.envelope_decode(plain)
                body = bytes([0xC1, 2 + len(payload)]) + payload if 2 + len(payload) <= 255 \
                    else bytes([0xC2, (2 + len(payload)) >> 8, (2 + len(payload)) & 0xFF]) + payload
            else:
                body = plain
            if resync:
                _rec({"ts": round(time.time(), 3), "dir": "RESYNC", "dropped": resync})
            return body

    def recv_frame(self, timeout=3):
        try:
            fr = self.read_frame_robust(timeout)
        except (TimeoutError, ConnectionError):
            return None
        self.rx += 1
        self._record("RX", fr)
        return self.parse(fr)

    def drain(self, seconds=3.0):
        out = []
        deadline = time.time() + seconds
        while time.time() < deadline:
            fr = self.recv_frame(timeout=max(0.2, deadline - time.time()))
            if fr is None:
                break
            out.append(fr)
        return out

    @staticmethod
    def parse(frame):
        if len(frame) < 4:
            return {"type": f"{frame[0]:02X}", "head": "--", "sub": "--",
                    "len": len(frame), "payload": frame[1:].hex(" ")}
        typ = frame[0]
        if typ == 0xC1:
            head, sub = frame[2], frame[3]
            payload = frame[4:]
        elif typ in (0xC2, 0xC4):
            head, sub = frame[3], frame[4]
            payload = frame[5:]
        else:
            head = sub = None
            payload = frame[1:]
        return {"type": f"{typ:02X}", "head": f"{head:02X}", "sub": f"{sub:02X}",
                "len": len(frame), "payload": payload.hex(" ")}

    def _record(self, direction, frame):
        p = self.parse(frame) if len(frame) >= 4 else {"raw": frame.hex(" ")}
        p.update({"ts": round(time.time(), 3), "dir": direction})
        _rec(p)

    # ---------- 场景脚本 ----------
    #: 8 方向 → (dx, dy)。取自原版 `word_140826940`（IDA 直读，2026-11-04），
    #: 索引 0 起顺时针：0=NW 1=N 2=NE 3=E 4=SE 5=S 6=SW 7=W。
    DIRS = ((-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0))

    def walk(self, x, y, direction=0, steps=1, path=None):
        """走路：`C1 07 A2 <X> <Y> <dir<<4 | steps> <dir<<4 ...>`（**无 sub**）。

        静态依据 `sub_14041CED0`（内码 0xD7）：
            X = p[3]、Y = p[4]、dir0 = p[5]>>4、steps = p[5]&0xF、
            第 i 步方向取 p[5 + ceil(i/2)]（i=1 取高 4 位，i=2 取低 4 位 …）
        落地：obj+352/354 = 起点，obj+386/388 = 终点，obj+356 = 首方向；
        成功后向视口广播 `C1 08 3D <slot_be> <X> <Y> <dir<<4>`。

        2026-11-04 活体验证：连发 5 帧，4 帧命中（首帧因登录残留态 MISS），
        方向 3/4/5/6/7 的位移与上表逐一吻合。
        """
        d = direction & 0x07
        steps = max(0, min(0xF, steps))
        seq = list(path) if path else [d] * steps
        packed = bytearray([x & 0xFF, y & 0xFF, (d << 4) | (steps & 0xF)])
        for i in range(0, len(seq), 2):
            hi = seq[i] & 0xF
            lo = (seq[i + 1] & 0xF) if i + 1 < len(seq) else 0
            packed.append((hi << 4) | lo)
        if not seq:
            packed.append(d << 4)
        return self.send_raw(0xA2, bytes(packed))

    def walk_heartbeat(self, x, y, skill=0, target=0):
        """★ 活跃帧（真·心跳）：**wire 0x10 → 内码 0x0E**（CGLiveClientRecv）。

        2026-11-05 订正：以前这里说「0x10 的真语义是位移/弹回帧」是**错的**。
        位移/弹回是**内码** 0x10（`sub_14041C0E0`）；而 **wire** 0x10 经重映射表
        （`ClientCodeRemap.Map[0x10] = 0x0E`，原版 `sub_1401A4420`）落到内码 0x0E。
        真客户端实发帧（`live_plain_L6_2026-10-17.json` 链解码）= `C1 0C 10 00` + 8B，
        38 条 / 66 条上行 —— 它最频繁的上行包。
        `bot_session.heartbeat()` 用同一形状；服务端回 `C1 03 0E` 并刷新 60s 看门狗。
        """
        payload = bytes([x & 0xFF, (skill >> 8) & 0xFF, y & 0xFF, skill & 0xFF,
                         target & 0xFF, (target >> 8) & 0xFF])
        return self.send_raw(0x10, payload)

    def action(self, direction, action, p6=0, p7=0, flag=0):
        """动作广播：`C1 08 42 <dir> <action> <flag> <p6> <p7>`（**无 sub**）。

        静态依据 `sub_14041C490`（内码 `0x18`，分发器 `case 24`）：
            obj+356 = p[3]（方向）
            obj+536 = p[4]（动作号）；0x80/0x81/0x82 另把 obj+544 置 640/897/1154
            p[5] == 1 ⇒ sub_14018C1D0 = **SetAnormalMain 反作弊标记**（写 obj+5452/5456 + 日志）
            p[6]/p[7] 原样进广播帧
        广播（视口 75 槽，`obj+1120`、6B/项）：`C1 09 C5 <slot_hi> <slot_lo> <dir> <action> <p6> <p7>`

        ⚠ `flag` 必须是 0。发 1 会被判“Attempt to modify main.exe/main.dll”并留痕。
        """
        if flag:
            raise ValueError("p[5]==1 会触发 SetAnormalMain 反作弊标记（obj+5452/5456 + 日志），别发")
        body = bytes([direction & 0x07, action & 0xFF, 0x00, p6 & 0xFF, p7 & 0xFF])
        return self.send_raw(0x42, body)

    def attack(self, target, skill=0):
        """技能攻击：wire `0x32` → 内码 `0x19` → `sub_140483370`（CGSkillAttackRecv）。

        帧（**无 sub**，两个 16 位值交错摆放）：
            `C1 07 32 <tgt_hi> <skill_hi> <tgt_lo> <skill_lo>`
        伪码：`target = (p[3]<<8)|p[5]`、`skill = (p[4]<<8)|p[6]`
        —— 注意不是直觉上的「先目标后技能」连续布局。

        门（`sub_140483370`）：
            state==3 · obj+130!=0 · obj+4660==0
            目标对象 state==3 且不是 (obj+128==1 && obj+30>0/obj+3432)
            obj+128==1 走技能表（sub_140464860 → sub_140463800 资格 → 等级/AG/耐久/冷却），
            否则把 skill 当 `obj+1000 + 32*skill` 的槽下标。
        执行：`sub_1404653D0(?, 攻击者槽, 目标槽, 技能记录)`；技能 58/395 会把目标强制成自己。
        """
        body = bytes([(target >> 8) & 0xFF, (skill >> 8) & 0xFF,
                      target & 0xFF, skill & 0xFF])
        return self.send_raw(0x32, body)

    def pickup(self, target):
        """拾取：wire `0x00` → 内码 `0x22` → `sub_140395E60`（CGItemGetRecv）。

        帧（**无 sub**，目标索引大端 16 位）：`C1 05 00 <hi> <lo>`
        伪码：`n0x12C = a2[4] | (a2[3] << 8)`

        与技能攻击的区别：**每道拒绝都写 SLog**，不会静默：
            [ItemGet][Reject] DieRegen / Interface.use / DuelSpectator /
            CharacterRestore transaction / PersonalShopReqDB / InventoryInsertItem(inventory full)
        成功回 `C1 16 00 <result> ...`（22 字节）。
        """
        body = bytes([(target >> 8) & 0xFF, target & 0xFF])
        return self.send_raw(0x00, body)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--scenario", default="walk", choices=["walk", "raw", "rawframe", "action", "idle"])
    ap.add_argument("--x", type=int, default=130)
    ap.add_argument("--y", type=int, default=130)
    ap.add_argument("--dir", type=int, default=3, choices=range(0, 8), help="0=NW 1=N 2=NE 3=E 4=SE 5=S 6=SW 7=W")
    ap.add_argument("--steps", type=int, default=1, choices=range(0, 16))
    ap.add_argument("--head", default="0xA2")
    ap.add_argument("--sub", default="0x00")
    ap.add_argument("--payload", nargs="*", default=[])
    ap.add_argument("--seconds", type=float, default=4.0)
    a = ap.parse_args()

    b = Bot().connect()
    try:
        print(f"login ok  account={b.account} char={b.char}")
        burst = b.drain(2.0)
        print(f"进图首波: {len(burst)} 帧")
        for f in burst[:8]:
            print(f"   RX {f['type']} head={f['head']} sub={f['sub']} len={f['len']:<4} {f['payload'][:44]}")

        if a.scenario == "walk":
            sent = b.walk(a.x, a.y, a.dir, a.steps)
            print(f"\nTX walk: {sent.hex(' ')}")
        elif a.scenario == "raw":
            h = int(a.head, 0); s = int(a.sub, 0)
            pl = bytes(int(v, 0) for v in a.payload)
            sent = b.send_frame(h, s, pl)
            print(f"\nTX raw: {sent.hex(' ')}")
        elif a.scenario == "rawframe":
            h = int(a.head, 0)
            pl = bytes(int(v, 0) for v in a.payload)
            sent = b.send_raw(h, pl)
            print(f"\nTX rawframe: {sent.hex(' ')}")
        elif a.scenario == "action":
            sent = b.action(a.dir, a.steps)   # 复用 --dir / --steps 当 dir / action
            print(f"\nTX action: {sent.hex(' ')}")

        got = b.drain(a.seconds)
        print(f"回帧 {len(got)} 帧:")
        for f in got[:20]:
            print(f"   RX {f['type']} head={f['head']} sub={f['sub']} len={f['len']:<4} {f['payload'][:48]}")
    finally:
        b.close()


if __name__ == "__main__":
    main()
