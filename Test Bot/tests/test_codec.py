# -*- coding: utf-8 -*-
"""离线回归（P0-4，2026-11-05）：codec + 分帧 + 金标向量 —— 不连服务器。

跑法（仓库根）:
    python "Test Bot/tests/test_codec.py"          # 或 python -m unittest discover -s "Test Bot/tests"

为什么现在必须有它：`TripleDES` 换代、`chain_encode` 手滑、信封补齐算错，这三类改动
在旧工作流里只能靠"连服务器试一把"才发现；而连接又有 accept 限流和 MEMB_STAT 脏写。
把这几条钉成离线断言，改 cipher 的代价就从"赌一次登录"降成"跑 0.2 秒"。
"""
import json
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, ROOT)

import mu_client_bot as bot  # noqa: E402
import bot_session as bs  # noqa: E402

GOLDEN = os.path.join(ROOT, "docs", "evidence", "gs-frame-golden", "golden_gs.json")
LOGIN_EV = os.path.join(ROOT, "evidence", "l6_login_probe_20261104.json")


def split_frames(raw):
    """把一串 C1 形明文切成帧（只依赖长度字节，不做信封）。

    ⚠ 长度不足的尾巴**不能**当成完整帧吞进去 —— 那是分帧层最常见的"看似成帧"假象。
    """
    out, i = [], 0
    while i + 3 <= len(raw):
        typ = raw[i]
        if typ in (0xC1, 0xC3):
            need = raw[i + 1]
        elif typ in (0xC2, 0xC4):
            need = (raw[i + 1] << 8) | raw[i + 2]
        else:
            raise AssertionError(f"非法帧头 {typ:02X} @ {i}")
        if i + need > len(raw):
            break
        out.append(raw[i:i + need])
        i += need
    return out, raw[i:]


class TestOuter(unittest.TestCase):
    def test_roundtrip(self):
        for raw in (b"\x00", bytes(range(16)), b"\xff" * 40, bytes(range(255))):
            self.assertEqual(bot.outer_decode(bot.outer_encode(raw)), raw)


class TestChain(unittest.TestCase):
    def test_chain_known_vector(self):
        # 登录帧（机器人自建）必须逐字节等于实测记录 —— 也是 cipher 换代的护栏
        with open(LOGIN_EV, encoding="utf-8") as f:
            ev = json.load(f)
        golden = [r for r in ev if r.get("login_wire_hex")][0]["login_wire_hex"]
        self.assertEqual(bot.build_login_frame("robot", "1111").hex(" "), golden)

    def test_hwid_frame(self):
        fr = bot.build_hwid_frame(bot.HWID if hasattr(bot, "HWID") else
                                  "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01")
        self.assertEqual(len(fr), 78)
        self.assertEqual(fr[:4], bytes([0xC1, 0x4E, 0x01, 0xFF]))


class TestEnvelope(unittest.TestCase):
    def test_roundtrip_various_sizes(self):
        for n in (1, 2, 7, 8, 9, 15, 16, 17, 31, 40):
            payload = bytes((i * 7 + 3) & 0xFF for i in range(n))
            wire = bot.envelope_encode(payload, counter=n & 0xFF)
            self.assertEqual(wire[0], 0xC3)
            self.assertEqual(len(wire), wire[1])
            self.assertEqual(bot.envelope_decode(wire), payload, f"n={n}")

    def test_login_frame_is_enveloped(self):
        fr = bot.build_login_frame("robot", "1111")
        # 上行登录是「信封 → 链 → 仿射」，外层第一个字节仍是 C3/C1 形
        self.assertIn(bot.outer_decode(fr[:1])[0], (0xC1, 0xC3))


class TestGoldenFraming(unittest.TestCase):
    """122 帧进图首波：每帧长度字节自洽、head/sub 可解析。"""

    @classmethod
    def setUpClass(cls):
        with open(GOLDEN, encoding="utf-8") as f:
            cls.golden = json.load(f)
        cls.frames = [fr for fr in cls.golden["pre_frames"] if isinstance(fr, dict)]

    def test_count(self):
        self.assertEqual(len(self.frames), 122)

    def test_length_consistent(self):
        for k, fr in enumerate(self.frames):
            typ = fr["type"]
            if typ == "C1":
                self.assertTrue(3 <= fr["len"] <= 0xFF, f"#{k} C1 len={fr['len']} 越界")
            elif typ == "C2":
                self.assertTrue(4 <= fr["len"] <= 0x4000, f"#{k} C2 len={fr['len']} 越界")
            else:
                self.fail(f"#{k} 未知 type {typ}")

    def test_payload_matches_declared_length(self):
        for k, fr in enumerate(self.frames):
            payload = bytes.fromhex(fr["payload"]) if fr["payload"] else b""
            header = 4 if fr["type"] == "C1" else 5
            self.assertEqual(len(payload), fr["len"] - header, f"#{k} {fr['head']}")

    def test_heads_are_hex(self):
        for k, fr in enumerate(self.frames):
            self.assertRegex(fr["head"], r"^[0-9A-F]{2}$", f"#{k}")
            self.assertRegex(fr["sub"], r"^[0-9A-F]{2}$", f"#{k}")

    def test_rebuild_roundtrip(self):
        """按 head/sub/payload 重建每帧，必须与原帧逐字节相同（C1 侧）。"""
        for k, fr in enumerate(self.frames):
            if fr["type"] != "C1":
                continue
            payload = bytes.fromhex(fr["payload"]) if fr["payload"] else b""
            rebuilt = bs.bot_c1(int(fr["head"], 16), int(fr["sub"], 16), payload)
            expect = f"c1 {fr['len']:02x} {fr['head']} {fr['sub']} {fr['payload']}".strip()
            self.assertEqual(rebuilt.hex(" ").upper(), expect.upper(), f"#{k} {fr['head']}")


class TestGoldenCases(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(GOLDEN, encoding="utf-8") as f:
            cls.golden = json.load(f)
        cls.cases = {c["id"]: c for c in cls.golden["cases"]}

    def test_heartbeat_is_wire_0x10(self):
        """活跃帧 = wire 0x10（→ 内码 0x0E）。0x0C 长度 + 9B payload，共 12B。"""
        fr = bs.heartbeat_frame()
        self.assertEqual(fr[:4], bytes([0xC1, 0x0C, 0x10, 0x00]))
        self.assertEqual(len(fr), 12)
        self.assertEqual(bs.HEARTBEAT_HEAD, 0x10)

    def test_golden_heartbeat_case_was_the_wrong_code(self):
        """2026-11-05 订正：golden 里那条 `c1 0e 0e ...` 是**错码**，服务端无回帧。

        它落在内码 0x00 的 handler 上，不刷新活跃 tick ⇒ 60s 后必被
        `[60000] Game response error causes conclusion` 踢线（实测件见 ROADMAP §9）。
        """
        case = self.cases["heartbeat"]
        wire = bytes.fromhex(case["request"]["wire"].replace(" ", ""))
        self.assertEqual(wire[2], 0x0E)
        self.assertEqual(case["replies"], [])

    def test_charlist_reply_is_move_free(self):
        # 角色列表请求在 golden 里无回帧 —— 记住这个"无回帧"是常态，不是失败
        self.assertEqual(self.cases["charlist"]["replies"], [])


class TestRemap(unittest.TestCase):
    """跨仓口径：wire 码 → 内码（`S21-GameServer/src/ClientCodeRemap.cs` 的 Map 表）。

    这张表决定了「发哪个 wire 码才会落到想要的那个 handler」——
    2026-11-05 就是因为把它当成恒等映射，心跳发成了 wire 0x0E（内码 0x00），60s 被踢。
    """

    REMAP = os.path.join(os.path.dirname(ROOT), "S21-GameServer", "src", "ClientCodeRemap.cs")

    @classmethod
    def setUpClass(cls):
        if not os.path.exists(cls.REMAP):
            raise unittest.SkipTest("重写侧源码不在本机：%s" % cls.REMAP)
        import re
        with open(cls.REMAP, encoding="utf-8") as fh:
            text = fh.read()
        body = text.split("private static readonly byte[] Map", 1)[1].split("};", 1)[0]
        cls.map = [int(t, 16) for t in re.findall(r"0x([0-9A-Fa-f]{2})", body)]

    def test_table_size(self):
        self.assertEqual(len(self.map), 256)

    def test_key_pairs(self):
        cases = {
            0x10: 0x0E,   # 心跳：wire 0x10 → 内码 0x0E（CGLiveClientRecv）
            0x0E: 0x00,   # ★ 坑：wire 0x0E 不是心跳，落到内码 0x00
            0xA2: 0xD7,   # 走路：wire 0xA2 → 内码 0xD7
            0x00: 0x22,   # 拾取：wire 0x00 → 内码 0x22
            0x32: 0x19,   # 技能：wire 0x32 → 内码 0x19
            0x42: 0x18,   # 动作：wire 0x42 → 内码 0x18
        }
        for wire, internal in cases.items():
            self.assertEqual(self.map[wire], internal, f"wire 0x{wire:02X} → 内码应 0x{internal:02X}")


class TestParseFrame(unittest.TestCase):
    def test_c1_no_sub_family(self):
        """0x3D（移动广播）是**无 sub** 族：第 3 字节 0x00 是 slot 高位，不是 sub。"""
        f = bs.parse_frame(bytes([0xC1, 0x08, 0x3D, 0x00, 0x28, 0x87, 0x84, 0x30]))
        self.assertEqual((f["type"], f["head"], f["sub"]), ("C1", "3D", None))
        self.assertEqual(f["payload"], "00 28 87 84 30")

    def test_c1_without_sub(self):
        f = bs.parse_frame(bytes([0xC1, 0x03, 0x0E]))
        self.assertEqual((f["type"], f["head"], f["sub"]), ("C1", "0E", None))
        self.assertEqual(f["payload"], "")

    def test_c2(self):
        body = bytes([0xA0, 0xE5]) + b"\x00" * 8
        fr = bytes([0xC2, 0x00, (len(body) + 3) & 0xFF]) + body
        f = bs.parse_frame(fr)
        self.assertEqual(f["type"], "C2")
        self.assertEqual((f["head"], f["sub"]), ("A0", "E5"))
        self.assertEqual(len(bytes.fromhex(f["payload"])), 8)


class TestDownlink(unittest.TestCase):
    """P1-1：下行解码注册表（未知进桶、解析器不抛异常）。"""

    def test_move_broadcast(self):
        import downlink as dl
        # 真实帧（logs/bot_session_p0.jsonl）：槽 40 / (135,132) / 方向 3
        ev = dl.decode_frame(bytes([0xC1, 0x08, 0x3D, 0x00, 0x28, 0x87, 0x84, 0x30]))
        self.assertEqual((ev.kind, ev.status), ("move_broadcast", "settled"))
        self.assertEqual(ev.fields, {"slot": 0x0028, "x": 0x87, "y": 0x84, "dir": 3, "dir_low": 0})

    def test_ack_and_heartbeat(self):
        import downlink as dl
        self.assertEqual(dl.decode_frame(bytes([0xC1, 0x03, 0x0E])).kind, "live_ack")
        self.assertEqual(dl.decode_frame(bytes([0xC1, 0x0C, 0x10, 0]) + b"\0" * 8).kind, "heartbeat")

    def test_unverified_is_flagged(self):
        import downlink as dl
        ev = dl.decode_frame(bytes([0xC1, 0x06, 0x14, 0x01, 0x01, 0x2C]))
        self.assertEqual(ev.kind, "viewport_removal")     # ★ 2026-11-05 订正：不是 damage
        self.assertEqual(ev.status, "settled")
        ev2 = dl.decode_frame(bytes([0xC1, 0x04, 0x0F, 0x23]))   # 0x0F 仍未证
        self.assertEqual(ev2.status, "unverified")

    def test_unknown_head_never_raises(self):
        import downlink as dl
        ev = dl.decode_frame(bytes([0xC1, 0x0C, 0xA0, 0x53, 0, 0xFF, 0, 0, 0x0A, 0, 5, 0]))
        self.assertEqual((ev.kind, ev.status), ("unknown", "unverified"))
        self.assertIn("len", ev.fields)

    def test_truncated_frames(self):
        import downlink as dl
        for raw in (b"", b"\xC1", b"\xC1\x08\x3D", b"\xC2\x00", b"\xFF\x01"):
            ev = dl.decode_frame(raw)          # 只要不抛异常即可
            self.assertIsNotNone(ev.kind)

    def test_golden_decodes_all(self):
        import downlink as dl
        golden = os.path.join(ROOT, "docs", "evidence", "gs-frame-golden", "golden_gs.json")
        ev, stats = dl.decode_golden(golden)
        self.assertEqual(len(ev), 122)
        self.assertEqual(sum(stats.values()), 122)
        self.assertTrue(all(e.kind for e in ev))


class TestStreamSplit(unittest.TestCase):
    def test_split_frames_no_residue(self):
        """整条字节流按长度字节切帧：拼回去必须逐字节相同（分帧层不改字节）。"""
        frames = [bytes([0xC1, 0x08, 0x3D, 0x00, 0x28, 0x87, 0x84, 0x30]),
                  bytes([0xC1, 0x03, 0x0E]),
                  bytes([0xC1, 0x0C, 0x10, 0x00]) + b"\x00" * 8]
        got, residue = split_frames(b"".join(frames))
        self.assertEqual(got, frames)
        self.assertEqual(residue, b"")

    def test_split_frames_keeps_partial(self):
        tail = b"\xC1\x08\x3D"
        got, residue = split_frames(bytes([0xC1, 0x03, 0x0E]) + tail)
        self.assertEqual(len(got), 1)
        self.assertEqual(residue, tail)


class TestDownlinkVitals(unittest.TestCase):
    """0x37 Life/Shield、0x27 Mana —— 用 DB 实测值当金标（bot1: Life 66714 / Mana 66702 / Shield 164187）。"""

    FRAME_37 = "c1 18 37 fe 9a 04 01 00 00 47 5d 3a 00 00 00 00 9a 04 01 00 00 00 00 00"
    FRAME_37B = "c1 18 37 fe 9a 04 01 00 00 47 5d 3a 5b 81 02 00 9a 04 01 00 5b 81 02 00"
    FRAME_27 = "c1 10 27 fe fd e8 00 00 8e 04 01 00 00 00 00 00"

    def _ev(self, hexs):
        import downlink as dl
        return dl.decode_frame(bytes.fromhex(hexs.replace(" ", "")))

    def test_life_and_shield(self):
        ev = self._ev(self.FRAME_37)
        self.assertEqual((ev.kind, ev.status), ("health_sync", "settled"))
        self.assertEqual(ev.fields["life"], 66714)
        self.assertEqual(ev.fields["shield"], 0)
        self.assertEqual(ev.fields["life2"], 66714)

    def test_life_shield_duplicate_consistency(self):
        ev = self._ev(self.FRAME_37B)
        self.assertEqual(ev.fields["shield"], 164187)
        self.assertEqual(ev.fields["shield2"], 164187)
        self.assertEqual(ev.fields["gap_frame9_11"], [0x47, 0x5D, 0x3A])   # 未证 gap，钉住形状

    def test_mana(self):
        ev = self._ev(self.FRAME_27)
        self.assertEqual(ev.kind, "stat_pair")
        self.assertEqual(ev.status, "unverified")     # Mana 已证，其余字段未证 ⇒ 整族仍标 unverified
        self.assertEqual(ev.fields["mana"], 66702)


class TestAppearRecords(unittest.TestCase):
    """0x12 玩家出现 / 0x13 对象出现 —— 原版实测记录布局（见 downlink 对应 docstring）。"""

    FRAME_12 = ("c2 00 49 12 01 d9 d8 89 94 00 01 ff 00 00 00 00 00 00 00 00 00 00 f0 00 00 00 00 00 ff "
                "62 6f 74 31 00 00 00 00 ab fc 89 94 03 00 ff ff 00 ff ff 00 ff ff 00 00 ff ff 00 00 "
                "13 00 04 01 9a 00 04 01 9a 00 00 00 00 ff 00 00")
    FRAME_13 = ("c2 00 75 13 04 00 30 02 23 8b 8a 8b 8a 30 00 00 00 00 00 00 00 00 02 00 00 00 0a 00 00 00 "
                "0a 00 00 00 28 00 f9 84 97 84 97 60 00 00 00 00 00 00 00 00 5a 00 54 89 40 00 54 89 40 00 "
                "00 00 36 02 fc 83 93 83 93 30 00 00 00 00 00 00 00 00 02 00 00 00 0a 00 00 00 0a 00 00 00 "
                "29 00 f0 93 91 93 91 10 00 00 00 00 00 00 00 00 02 00 00 00 32 00 00 00 32 00 00")

    def _ev(self, hexs):
        import downlink as dl
        return dl.decode_frame(bytes.fromhex(hexs.replace(" ", "")))

    def test_player_appear(self):
        ev = self._ev(self.FRAME_12)
        self.assertEqual((ev.kind, ev.status), ("player_appear", "settled"))
        p = ev.fields["players"][0]
        self.assertEqual((p["slot"], p["name"], p["x"], p["y"]), (23000, "bot1", 137, 148))
        self.assertTrue(p["state1"])
        self.assertEqual((p["tx"], p["ty"]), (137, 148))

    def test_object_appear_batch(self):
        ev = self._ev(self.FRAME_13)
        self.assertEqual((ev.kind, ev.status), ("object_appear", "settled"))
        self.assertEqual(ev.fields["count"], 4)
        got = [(o["slot"], o["class"], o["x"], o["y"]) for o in ev.fields["objects"]]
        self.assertEqual(got, [(0x30, 0x0223, 139, 138), (0x28, 0x00F9, 132, 151),
                               (0x36, 0x02FC, 131, 147), (0x29, 0x00F0, 147, 145)])

    def test_name_offset_is_24_not_26(self):
        """钉死一个**重写侧差异**：原版名字在记录 [24..31]，重写 `WritePlayerAppearRecord` 写 [26..33]。"""
        import downlink as dl
        ev = self._ev(self.FRAME_12)
        rec = bytes.fromhex(self.FRAME_12.replace(" ", ""))[5:]
        self.assertEqual(rec[24:32], b"bot1\x00\x00\x00\x00")
        self.assertNotEqual(rec[26:34], b"bot1\x00\x00\x00\x00")
        self.assertEqual(ev.fields["players"][0]["name"], "bot1")


class TestWorld(unittest.TestCase):
    def test_replay_session(self):
        import world
        log = os.path.join(ROOT, "logs", "bot_session_p0.jsonl")
        if not os.path.exists(log):
            self.skipTest("缺 logs/bot_session_p0.jsonl（本轮实跑产物）")
        w = world.replay_jsonl(log, "bot1")
        snap = w.snapshot()
        self.assertIsNotNone(snap["me"])
        self.assertEqual(snap["me"]["slot"], 23000)
        self.assertEqual((snap["me"]["x"], snap["me"]["y"]), (137, 148))
        # DB 金标：Life 66714 / Shield 164187 / Mana 66702；五维 33342/33333/33333/33333/0
        self.assertEqual((snap["life"], snap["shield"], snap["mana"]), (66714, 164187, 66702))
        self.assertEqual(snap["stats"], [33342, 33333, 33333, 33333, 0])
        self.assertGreaterEqual(len(snap["actors"]), 4)
        self.assertGreater(snap["counts"]["unknown"], 0)

    def test_unknown_not_applied(self):
        import downlink as dl
        import world
        w = world.WorldModel("bot1")
        w.apply(dl.decode_frame(bytes([0xC1, 0x0C, 0xA0, 0x53] + [0] * 8)))
        self.assertEqual(w.counts["applied"], 0)
        self.assertEqual(w.counts["unknown"], 1)

    def test_unverified_field_whitelist(self):
        import downlink as dl
        import world
        w = world.WorldModel("bot1")
        ok = w.apply(dl.decode_frame(bytes.fromhex(
            "c1 10 27 fe fd e8 00 00 8e 04 01 00 00 00 00 00".replace(" ", ""))))
        self.assertTrue(ok)
        self.assertEqual(w.mana, 66702)
        # 未在白名单里的未证族（0x0F 子码）不进模型
        self.assertFalse(w.apply(dl.decode_frame(bytes([0xC1, 0x04, 0x0F, 0x23]))))


class TestViewportRemoval(unittest.TestCase):
    """0x14 = 对象移除（**settled**，2026-11-05 订正：不是伤害帧）。"""

    def test_single(self):
        import downlink as dl
        ev = dl.decode_frame(bytes([0xC1, 0x06, 0x14, 0x01, 0x00, 0x28]))
        self.assertEqual((ev.kind, ev.status), ("viewport_removal", "settled"))
        self.assertEqual(ev.fields["slots"], [0x0028])
        self.assertEqual(ev.fields["sub"], 1)

    def test_batch(self):
        import downlink as dl
        fr = bytes([0xC1, 0x0A, 0x14, 0x03, 0x00, 0x28, 0x01, 0x2C, 0x00, 0x36])
        ev = dl.decode_frame(fr)
        self.assertEqual(ev.fields["slots"], [0x0028, 0x012C, 0x0036])

    def test_world_drops_actor(self):
        import downlink as dl
        import world
        w = world.WorldModel("bot1")
        w.apply(dl.decode_frame(bytes.fromhex(
            "c2 00 75 13 04 00 30 02 23 8b 8a 8b 8a 30 00 00 00 00 00 00 00 00 02 00 00 00 0a 00 00 00 "
            "0a 00 00 00 28 00 f9 84 97 84 97 60 00 00 00 00 00 00 00 00 5a 00 54 89 40 00 54 89 40 00 "
            "00 00 36 02 fc 83 93 83 93 30 00 00 00 00 00 00 00 00 02 00 00 00 0a 00 00 00 0a 00 00 00 "
            "29 00 f0 93 91 93 91 10 00 00 00 00 00 00 00 00 02 00 00 00 32 00 00 00 32 00 00".replace(" ", ""))))
        self.assertIn(0x30, w.actors)
        w.apply(dl.decode_frame(bytes([0xC1, 0x06, 0x14, 0x01, 0x00, 0x30])))
        self.assertNotIn(0x30, w.actors)
        self.assertEqual(len(w.actors), 3)


class TestAbDiff(unittest.TestCase):
    """P2 对拍逻辑：掩码 + 只报「两侧各自恒定且不同」的字节。"""

    def _frame_3d(self, slot, x, y, d=3):
        return bytes([0xC1, 0x08, 0x3D, (slot >> 8) & 0xFF, slot & 0xFF, x, y, d << 4])

    def test_head_of(self):
        import ab_diff as ab
        self.assertEqual(ab.head_of(bytes([0xC1, 0x08, 0x3D, 0, 0x28, 0x89, 0x94, 0x30])), 0x3D)
        self.assertEqual(ab.head_of(bytes([0xC2, 0x00, 0x75, 0x13, 0x04])), 0x13)
        self.assertIsNone(ab.head_of(b"\xC1"))

    def test_mask_kills_slot_only(self):
        """坐标**不掩**：同输入两侧应当一致，掩掉就等于把该比的丢了。"""
        import ab_diff as ab
        m = ab.mask_frame(self._frame_3d(0x0028, 0x89, 0x94))
        self.assertEqual(list(m[3:5]), [0, 0])            # 槽号归零
        self.assertEqual((m[5], m[6]), (0x89, 0x94))      # X/Y 保留
        self.assertEqual(m[7], 0x30)                      # 方向保留

    def test_mask_record_slots(self):
        import ab_diff as ab
        fr = bytearray([0xC2, 0x00, 0x75, 0x13, 0x01]) + bytearray(28)
        fr[5] = 0xD9; fr[6] = 0xD8
        m = ab.mask_frame(bytes(fr))
        self.assertEqual((m[5], m[6]), (0, 0))

    def test_diff_reports_stable_and_presence(self):
        import ab_diff as ab
        a = [self._frame_3d(0x28, 0x89, 0x94), bytes([0xC1, 0x06, 0x37, 0xFE, 1, 2, 3, 4, 5, 6, 7, 8, 9])]
        b = [self._frame_3d(0x29, 0x8A, 0x95), bytes([0xC1, 0x06, 0x41, 1, 2, 3])]
        rep = ab.diff(a, b)
        self.assertIn("0x37", rep["only_in_a"])
        self.assertIn("0x41", rep["only_in_b"])
        self.assertIn("0x3D", rep["heads"])             # 两侧都有 → 进逐族比较

    def test_noise_not_reported(self):
        """一侧内部就在变的字节不能当「稳定差异」报出来。"""
        import ab_diff as ab
        a = [self._frame_3d(0x28, 0x89, 0x94), self._frame_3d(0x28, 0x90, 0x95)]
        b = [self._frame_3d(0x28, 0x91, 0x96), self._frame_3d(0x28, 0x92, 0x97)]
        rep = ab.diff(a, b)
        self.assertEqual(rep["heads"]["0x3D"].get("stable_diffs", {}), {})


class TestEquipNotify55(unittest.TestCase):
    """0x55 族按 sub+长度分派；`55 57` 52B 用 DB 五维值当金标（bot1: 33342/33333/33333/33333/0）。"""

    F57 = ("c1 34 55 57 3e 82 00 00 35 82 00 00 35 82 00 00 35 82 00 00 00 00 00 00 "
           "00 00 00 00 00 00 00 00 "
           "3e 82 00 00 35 82 00 00 35 82 00 00 35 82 00 00 00 00 00 00")
    F56 = ("c1 fb 55 56 00 00 00 00 00 00 00 00 3e 82 00 00 35 82 00 00 35 82 00 00 "
           "35 82 00 00 00 00 00 00 5a 00 00 00")
    F94 = "c1 0c 55 94 14 00 00 00 14 00 00 00"

    def _ev(self, hexs):
        import downlink as dl
        return dl.decode_frame(bytes.fromhex(hexs.replace(" ", "")))

    def test_recalc_notify_settled(self):
        ev = self._ev(self.F57)
        self.assertEqual((ev.kind, ev.status), ("equip_notify", "settled"))
        self.assertEqual([s["sum"] for s in ev.fields["stats"]], [33342, 33333, 33333, 33333, 0])
        self.assertEqual([s["diff"] for s in ev.fields["stats"]], [0, 0, 0, 0, 0])
        self.assertEqual(ev.fields["totals"], [33342, 33333, 33333, 33333, 0])
        self.assertEqual(ev.fields["levelup"], 0)

    def test_info251_unverified(self):
        ev = self._ev(self.F56)
        self.assertEqual(ev.status, "unverified")
        self.assertEqual(ev.fields["sub_kind"], "info251")
        self.assertEqual(ev.fields["totals_at_8"], [33342, 33333, 33333, 33333, 0])

    def test_misc94(self):
        ev = self._ev(self.F94)
        self.assertEqual((ev.status, ev.fields["sub_kind"]), ("unverified", "misc94"))
        self.assertEqual(ev.fields["u32"], [20, 20])

    def test_world_tracks_stats(self):
        import downlink as dl
        import world
        w = world.WorldModel("bot1")
        w.apply(dl.decode_frame(bytes.fromhex(self.F57.replace(" ", ""))))
        self.assertEqual(w.stats, [33342, 33333, 33333, 33333, 0])
        self.assertEqual(w.levelup, 0)


class TestMapData(unittest.TestCase):
    """地形表（Terrain1.att = Lorencia）：判据 `(cell&4)==0 ∧ (cell&8)==0` 可落、`&1` 安全区。"""

    @classmethod
    def setUpClass(cls):
        import mapdata
        cls.md = mapdata.MapData()
        cls.t = cls.md.load(0)
        if cls.t is None:
            raise unittest.SkipTest("缺 Terrain1.att（重写侧 Data\\Terrain 不在本机）")

    def test_loaded_shape(self):
        d = self.md.describe(0)
        self.assertTrue(d["loaded"])
        self.assertEqual(d["file"], "Terrain1.att")
        self.assertEqual(d["size"], [256, 256])
        self.assertGreater(d["safe_cells"], 0)

    def test_walkable_bits(self):
        self.assertTrue(self.t.walkable(137, 145))
        self.assertFalse(self.t.walkable(138, 145))     # cell 0x04 = 占位
        self.assertFalse(self.t.walkable(138, 146))
        self.assertFalse(self.t.walkable(-1, 0))        # 越界 = 不可落

    def test_dirs_match_live_probe(self):
        """活体 8 方向探针在 (137,145) 实测 E/SE 被挡 —— 与地形表预测一致。"""
        ds = self.t.dirs_walkable(137, 145)
        self.assertNotIn(3, ds)      # E
        self.assertNotIn(4, ds)      # SE
        self.assertIn(5, ds)         # S
        self.assertEqual(ds, [0, 1, 5, 6, 7])

    def test_path_exists_and_is_walkable(self):
        p = self.t.path((137, 148), (113, 131))
        self.assertEqual(len(p), 25)
        for x, y in p:
            self.assertTrue(self.t.walkable(x, y), f"路径点 ({x},{y}) 不可落")
        for (x1, y1), (x2, y2) in zip(p, p[1:]):
            self.assertLessEqual(max(abs(x1 - x2), abs(y1 - y2)), 1)


class TestParityGaps(unittest.TestCase):
    """登记单：结构校验 + 导出向量**不得**被 reconcile 当成 L6 证据。"""

    def test_validate_clean(self):
        import parity_gaps as pg
        doc = pg.load()
        errors, warnings = pg.validate(doc)
        self.assertEqual(errors, [])
        self.assertEqual(warnings, [])

    def test_emit_tier_is_live_bot(self):
        import parity_gaps as pg
        doc = pg.load()
        vectors = pg.emit(doc, os.path.join(ROOT, "logs", "_test_vectors.json"))
        self.assertGreater(len(vectors), 0)
        self.assertEqual({v["tier"] for v in vectors}, {"live-bot"})

    def test_reconcile_rule_cannot_bump(self):
        """复刻 gs_gap_reconcile 的 L6 判据：向量 id/source（小写）里出现 0x<code> 且 tier=live-original。

        我们的向量即使匹配到码，tier 是 live-bot ⇒ 不得产出任何 L6 命中。
        """
        import re
        import parity_gaps as pg
        vectors = pg.emit(pg.load(), os.path.join(ROOT, "logs", "_test_vectors.json"))
        hits = []
        for v in vectors:
            blob = (v.get("id", "") + " " + v.get("source", "")).lower()
            for code in range(0x00, 0x100):
                if re.search(rf"0x{code:02x}\b", blob) and v.get("tier") == "live-original":
                    hits.append((code, v["id"]))
        self.assertEqual(hits, [])

    def test_heads_are_upper_hex(self):
        import re
        import parity_gaps as pg
        for g in pg.load()["gaps"]:
            for h in g["heads"]:
                self.assertTrue(re.fullmatch(r"0x[0-9A-F]{2}", h), h)


if __name__ == "__main__":
    unittest.main(verbosity=2)
