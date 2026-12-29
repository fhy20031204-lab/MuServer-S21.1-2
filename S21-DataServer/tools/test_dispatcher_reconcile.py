import unittest
from dispatcher_reconcile import build_routes, reconcile


class RouteCoverageTest(unittest.TestCase):
    def setUp(self):
        self.profile = [{"head": "0x12", "sub": "0x33"}, {"head": "0x17", "sub": "-"}]
        self.overlay = {"retired_aggregate_heads": ["17"],
                        "added_keys": ["12/31", "12/34", "17/33", "18/07"],
                        "required_exact_keys": ["12/31", "12/34", "17/33", "18/07"],
                        "reviewed_effects": {}, "default_sub_branches": 0}
        self.inventory = [{"Head": h, "SubHead": s, "Handler": "ActualHandler"}
                          for h, s in [(0x12, 0x33), (0x12, 0x31), (0x12, 0x34), (0x17, 0x33), (0x18, 7)]]

    def test_parent_not_counted_as_additional_leaf(self):
        _, routes = build_routes(self.profile, self.overlay)
        self.assertEqual(len(routes), 5)
        self.assertNotIn((0x17, None), routes)

    def test_each_old_missing_branch_must_turn_red(self):
        self.assertFalse(reconcile(self.profile, self.overlay, self.inventory)["missing_required_exact_keys"])
        for h, s in [(0x12, 0x31), (0x12, 0x34), (0x17, 0x33), (0x18, 7)]:
            with self.subTest(head=h, sub=s):
                inventory = [row for row in self.inventory if (row["Head"], row["SubHead"]) != (h, s)]
                result = reconcile(self.profile, self.overlay, inventory)
                self.assertEqual(len(result["missing_required_exact_keys"]), 1)
                self.assertEqual(result["counts"]["missing_registration"], 1)

    def test_wrong_delete_key_or_wildcard_cannot_hide_missing_update(self):
        inventory = [{"Head": 0x12, "SubHead": 0x33, "Handler": "Delete"},
                     {"Head": 0x12, "SubHead": None, "Handler": "OldWildcard"}]
        result = reconcile(self.profile, self.overlay, inventory)
        self.assertIn("12/34", result["missing_required_exact_keys"])
        self.assertEqual(next(row for row in result["routes"] if row["key"] == "12/34")["state"], "missing_registration")

    def test_duplicate_runtime_key_fails_instead_of_overwriting(self):
        with self.assertRaisesRegex(ValueError, "duplicate runtime key"):
            reconcile(self.profile, self.overlay, self.inventory + self.inventory[:1])

    def test_reviewed_branch_map_closes_head_row_only_when_complete(self):
        profile = self.profile + [{"head": "0x90", "sub": "-"}]
        overlay = dict(self.overlay, reviewed_branch_maps={
            "90": {"branches": {"00": "a", "01": "b", "20": "c", "21": "d"}}})
        inventory = self.inventory + [{"Head": h, "SubHead": s, "Handler": "H"}
                                      for h, s in [(0x90, 0x00), (0x90, 0x01), (0x90, 0x20), (0x90, 0x21)]]
        row = next(r for r in reconcile(profile, overlay, inventory)["routes"] if r["key"] == "90/-")
        self.assertEqual(row["state"], "branch_map_reviewed")
        self.assertEqual(reconcile(profile, overlay, inventory)["counts"]
                         ["head_sub_mapping_requires_review"], 0)

        incomplete = [row for row in inventory if (row["Head"], row["SubHead"]) != (0x90, 0x21)]
        row = next(r for r in reconcile(profile, overlay, incomplete)["routes"] if r["key"] == "90/-")
        self.assertEqual(row["state"], "head_sub_mapping_requires_review")

    def test_head_wildcard_registration_matches_sub_agnostic_native_case(self):
        profile = self.profile + [{"head": "0x24", "sub": "-"}]
        overlay = dict(self.overlay, reviewed_branch_maps={})
        inventory = self.inventory + [{"Head": 0x24, "SubHead": None, "Handler": "CSNS"}]
        row = next(r for r in reconcile(profile, overlay, inventory)["routes"] if r["key"] == "24/-")
        self.assertEqual(row["state"], "registered")
        self.assertEqual(row["handler"], "CSNS")


if __name__ == "__main__":
    unittest.main()
