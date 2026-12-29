import unittest
import tempfile
from pathlib import Path

from gen_outbound_heads import (gated_values, if_gates, invocations, literal, mask_csharp,
                                method_routed_subs, production_sources, ROOT, SRC, scan_file,
                                split_args, classify_dynamic)


class OutboundParserTests(unittest.TestCase):
    def test_constructor_candidates_exclude_commented_registrations(self):
        with tempfile.TemporaryDirectory(dir=ROOT / "build") as temp:
            root = Path(temp)
            source = root / "Handlers.cs"
            source.write_text("""class H {
                byte _sub; H(byte sub) { _sub = sub; }
                async Task Go() { await c.SendFrameAsync(0xFD, _sub, f, ct); }
            }
            class Host { void Setup() { new H(0x10); new H(0x11); /* new H(0x99); */ } }
            """, encoding="utf-8")
            rows = classify_dynamic(scan_file(source), root)
            self.assertEqual(len(rows), 1)
            self.assertEqual(rows[0][2:4], ("0xFD", "0x10|0x11"))
            self.assertEqual(rows[0][5], "classified/registered-candidates")

    def test_dynamic_transport_is_outbound_forwarding(self):
        with tempfile.TemporaryDirectory(dir=ROOT / "build") as temp:
            root = Path(temp)
            source = root / "DataServerHost.cs"
            source.write_text("class H { async Task Go() { await c.SendFrameAsync(head, sub, f, ct); } }", encoding="utf-8")
            rows = classify_dynamic(scan_file(source), root)
            self.assertEqual(rows[0][5], "transport/forwarded")
            self.assertIn("outbound", rows[0][6])

    def test_switch_helper_propagates_exact_cases(self):
        with tempfile.TemporaryDirectory(dir=ROOT / "build") as temp:
            root = Path(temp)
            source = root / "Query.cs"
            source.write_text("""class H {
                async Task Dispatch() { switch(sub) { case 0x01: await Reply(req, sub); break;
                    case 0x03: await Reply(req, sub); break; } }
                async Task Reply(byte[] req, byte sub) { await c.SendFrameAsync(0x28, sub, f, ct); }
            }""", encoding="utf-8")
            rows = classify_dynamic(scan_file(source), root)
            self.assertEqual(rows[0][2:4], ("0x28", "0x01|0x03"))

    def test_full_frame_resolution_survives_line_drift(self):
        with tempfile.TemporaryDirectory(dir=ROOT / "build") as temp:
            source = Path(temp) / "CGuildE0Handler.cs"
            source.write_text("\n" * 33 + "class H { async Task BroadcastAsync() { await _broadcast(f31, ct); } }", encoding="utf-8")
            rows = scan_file(source)
            self.assertEqual(rows[0][2:4], ("0xE0", "0x00"))

    def test_outbound_73_delegate_is_not_an_inbound_dead_family(self):
        rows = scan_file(ROOT / "S21-DataServer/src/Handlers/CDeepDiveHandlers.cs")
        self.assertTrue(any(r[2:4] == ("0x73", "0x00") and r[7] == "delegate" for r in rows))

    def test_guild_frame_only_delegate_resolves_contract(self):
        rows = scan_file(ROOT / "S21-DataServer/src/Handlers/CGuildE0Handler.cs")
        self.assertEqual(sum(r[7] == "delegate" and r[5] == "static" and r[2:4] == ("0xE0", "0x00") for r in rows), 4)

    def test_login_full_frame_delegate_resolves_from_frame_bytes(self):
        rows = scan_file(ROOT / "S21-DataServer/src/Handlers/CLoginChainHandlers.cs")
        self.assertTrue(any(r[7] == "delegate" and r[2:4] == ("0xE0", "0x00") and "[8..9]" in r[6] for r in rows))
    def test_nested_arguments_split(self):
        self.assertEqual(split_args('frame, Make(x, y), "fake, ) SendFrameAsync(1,2)", /* , ) */ 0x20, ct'),
                         ["frame", "Make(x, y)", '"fake, ) SendFrameAsync(1,2)"', "/* , ) */ 0x20", "ct"])

    def test_byte_literals_only(self):
        self.assertEqual(literal("0xE0"), "0xE0")
        self.assertEqual(literal("224"), "0xE0")
        self.assertEqual(literal("head"), "")
        self.assertEqual(literal("0x100"), "")

    def test_multiline_invocation_and_method_declaration_exclusion(self):
        src = "Task SendFrameAsync(byte h, byte s) { }\n" \
              "await conn.SendFrameAsync(0xE0,\n 0x02, payload, ct);"
        found = list(invocations(src, "SendFrameAsync"))
        self.assertEqual(len(found), 1)
        self.assertEqual(found[0][1][:2], ["0xE0", "0x02"])

    def test_comments_and_string_examples_are_not_calls(self):
        src = '''// SendFrameAsync(1, 2, payload, ct);\n/* BroadcastDevsFrameAsync(f, 1, 2); */\nvar s = "SendFrameAsync(3, 4)";\nvar v = @"BroadcastFrameAsync(1, 2)";\nawait conn.SendFrameAsync(0xE0, 0x02, payload, ct);'''
        found = list(invocations(src, "SendFrameAsync"))
        self.assertEqual(len(found), 1)
        self.assertEqual(found[0][1][:2], ["0xE0", "0x02"])
        self.assertEqual(list(invocations(src, "BroadcastDevsFrameAsync")), [])
        self.assertEqual(list(invocations(src, "BroadcastFrameAsync")), [])

    def test_mask_preserves_newlines_and_ignores_string_brackets(self):
        src = '"( fake, )"\nCall(a, Make(b, c), "x,y")'
        masked = mask_csharp(src)
        self.assertEqual(masked.count("\n"), src.count("\n"))
        call = src.index("Call(") + len("Call")
        self.assertEqual(split_args(src[call + 1:-1]), ["a", "Make(b, c)", '"x,y"'])

    def test_gate_conditions_pin_values_by_polarity(self):
        self.assertEqual(gated_values("_sub == 0x06 || _sub == 0x08", "_sub", "=="), {"0x06", "0x08"})
        # && 里的其它子句只会再收窄，不放松 == 的结论
        self.assertEqual(gated_values("_sub == 0x05 && b.Length < 56", "_sub", "=="), {"0x05"})
        # || 里掺了别的条件就说不清「进块 ⇒ 一定是这些子码」
        self.assertEqual(gated_values("_sub == 0x05 || _options.Foo", "_sub", "=="), set())
        # 反向门配 return ⇒ 过了门必有 _sub==0x05，掺别的条件不影响
        self.assertEqual(gated_values("_sub != 0x05 || b.Length < 56", "_sub", "!="), {"0x05"})
        # && 链必须整条都是 !=，否则「块后可达」推不出子码
        self.assertEqual(gated_values("_sub != 0x05 && _x", "_sub", "!="), set())
        self.assertEqual(gated_values("_sub != 0x05 && _sub != 0x06", "_sub", "!="), {"0x05", "0x06"})
        self.assertEqual(gated_values("_sub == 0x01 && _head != 0x02 || _sub == 0x03", "_sub", "=="), set())

    def test_if_gates_yield_condition_and_block_start(self):
        src = "if (_sub == 0x22)\n{\n  await ReadAsync(b, connection, ct);\n}\nelse\n{\n  await WriteAsync(b, ct);\n}"
        gates = list(if_gates(src))
        self.assertEqual([cond for cond, _ in gates], ["_sub == 0x22"])
        self.assertEqual(src[gates[0][1]], "{")
        self.assertEqual(list(if_gates("if (x) return;")), [])      # 块不是 '{' 起头 ⇒ 不当门

    def test_if_else_router_restricts_helper_subcodes(self):
        src = ("class CH\n{\n"
               "  public byte _sub;\n"
               "  public async Task HandleAsync(byte[] b, ServerConnection c, CancellationToken ct)\n"
               "  {\n    if (_sub == 0x22) { await ReadAsync(b, c, ct); } else { await WriteAsync(b, ct); }\n  }\n"
               "  private async Task ReadAsync(byte[] b, ServerConnection c, CancellationToken ct)\n"
               "  { await c.SendFrameAsDevsAsync(f, 0xFD, _sub, ct); }\n"
               "  private async Task WriteAsync(byte[] b, CancellationToken ct) { }\n}\n")
        self.assertEqual(method_routed_subs(src, "_sub", "ReadAsync"), {"0x22"})
        self.assertEqual(method_routed_subs(src, "_sub", "HandleAsync"), set())

    def test_candidate_rows_keep_head_and_sub_provenance(self):
        # 表达式列曾因循环变量遮蔽只剩子码表达式 ⇒ 出站键的来源读不出来
        # ⚠ candidate sets 是 classify_dynamic 的产物，scan_file 单独调永远看不到
        rows = classify_dynamic(scan_file(ROOT / "S21-DataServer/src/Handlers/CCashShop18Handler.cs"), SRC)
        dyn = [r for r in rows if "outbound candidate sets=" in r[6]]
        self.assertTrue(dyn)
        self.assertTrue(all(r[6].startswith("head=") and ";sub=" in r[6] for r in dyn),
                        [r[6][:60] for r in dyn if not r[6].startswith("head=")])

    def test_or_gate_narrows_to_the_enclosing_branch_literals(self):
        # scan_file 的行号是 int ⇒ 键与过滤都必须用 int（曾因写成 "237"/"95" 永远取不到行）
        scanned = classify_dynamic(scan_file(ROOT / "S21-DataServer/src/Handlers/CCashShop18Handler.cs"), SRC)
        rows = {(r[1], r[2], r[3]): r[5] for r in scanned}
        self.assertEqual(rows[(237, "0x18", "0x06|0x08")], "classified/registered-candidates")
        lock = classify_dynamic(scan_file(ROOT / "S21-DataServer/src/Handlers/CMultiPostListHandler.cs"), SRC)
        self.assertEqual([(r[2], r[3]) for r in lock if r[1] == 95], [("0xFD", "0x22")])

    def test_generated_and_build_tree_sources_are_excluded(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Handlers").mkdir()
            (root / "bin" / "Debug").mkdir(parents=True)
            (root / "obj").mkdir()
            (root / "Handlers" / "Real.cs").write_text("class Real {}", encoding="utf-8")
            (root / "Handlers" / "Generated.g.cs").write_text("class Gen {}", encoding="utf-8")
            (root / "bin" / "Debug" / "Build.cs").write_text("class Build {}", encoding="utf-8")
            (root / "obj" / "Generated.cs").write_text("class Obj {}", encoding="utf-8")
            self.assertEqual([p.relative_to(root).as_posix() for p in production_sources(root)],
                             ["Handlers/Real.cs"])


if __name__ == "__main__":
    unittest.main()
