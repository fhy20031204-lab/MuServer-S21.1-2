import unittest

from export_dispatcher_headmap import parse_dispatcher


class DispatcherHeadmapTests(unittest.TestCase):
    def test_nested_labels_are_subs_and_empty_default_are_retained(self):
        calls = "\n".join(f"sub_{i:06X}();" for i in range(10))
        pseudo = f'''void __fastcall sub_140000000() {{
  switch ( *(_BYTE *)(v5 + 8) ) {{
    case 1:
      switch ( *(_BYTE *)(v5 + 6) ) {{
        case 0:
          {calls}
          sub_140000010("EXEC WZ_TestProcedure 1");
          break;
        default:
          return;
      }}
      break;
    case 2:
      return;
    default:
      return;
  }}
}}'''
        result = parse_dispatcher(pseudo, "0x140000000")
        leaves = result["leaves"]
        self.assertEqual({leaf["head"] for leaf in leaves}, {"0x01", "0x02", "default"})
        self.assertFalse(any(leaf["head"] == "0x00" for leaf in leaves))
        self.assertEqual(result["head_offset"], 8)
        sub = next(leaf for leaf in leaves if leaf["head"] == "0x01" and leaf["sub"] == "0x00")
        self.assertEqual(len(sub["calls"]), 11)
        self.assertEqual(sub["sql"], ["EXEC WZ_TestProcedure 1"])
        self.assertEqual(next(leaf for leaf in leaves if leaf["head"] == "0x02")["calls"], [])
        self.assertEqual(next(leaf for leaf in leaves if leaf["head"] == "default")["calls"], [])

    def test_unbalanced_switch_fails_closed(self):
        with self.assertRaisesRegex(ValueError, "unbalanced"):
            parse_dispatcher("void f(){ switch(*(_BYTE *)(v+8)) { case 1: return;", "f")


if __name__ == "__main__":
    unittest.main()
