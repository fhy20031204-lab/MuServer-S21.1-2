"""Regression checks for explicit partial-family stage ceilings."""

import csv
import os
import unittest

import gs_gap_reconcile as reconcile


class StageCapTests(unittest.TestCase):
    def test_blank_cap_preserves_existing_stage(self):
        self.assertEqual(reconcile.apply_stage_cap("L5 实装", ""), "L5 实装")
        self.assertEqual(reconcile.apply_stage_cap("L3 帧取证", "-"), "L3 帧取证")

    def test_cap_only_limits_partial_d1_eb_parent_codes(self):
        overlay = os.path.join(reconcile.DOCS, "gs_code_status_overlay.tsv")
        caps = {}
        with open(overlay, encoding="utf-8", newline="") as stream:
            for row in csv.reader(stream, delimiter="\t"):
                if len(row) > 5 and row[5].strip():
                    caps[row[0].strip().upper()] = row[5].strip()

        self.assertEqual(caps, {"0XD1": "L3", "0XEB": "L3"})
        self.assertEqual(reconcile.apply_stage_cap("L5 实装", caps["0XD1"]), "L3 帧取证")
        self.assertEqual(reconcile.apply_stage_cap("L4 注册", caps["0XEB"]), "L3 帧取证")

        # The current generated code ledger must apply the cap to those parents,
        # while child progress remains individually represented in the unit ledger.
        coverage = os.path.join(reconcile.DOCS, "gs_coverage_ledger.tsv")
        with open(coverage, encoding="utf-8", newline="") as stream:
            stages = {row[0].upper(): row[7] for row in csv.reader(stream, delimiter="\t")
                      if row and row[0].startswith("0x")}
        self.assertEqual(stages["0XD1"], "L3 帧取证")
        self.assertEqual(stages["0XEB"], "L3 帧取证")

        units_path = os.path.join(reconcile.DOCS, "gs_unit_ledger.tsv")
        with open(units_path, encoding="utf-8", newline="") as stream:
            units = {row[0].upper(): row for row in csv.reader(stream, delimiter="\t")
                     if row and row[0].startswith("0x")}
        expected = {"0XD1/00", "0XD1/01", "0XD1/02", "0XEB/00", "0XEB/01"}
        self.assertTrue(expected.issubset(units))
        self.assertNotIn("0XD1", units)
        self.assertNotIn("0XEB", units)
        self.assertEqual(units["0XD1/00"][7], "sub_1403A8800")
        self.assertEqual(units["0XD1/01"][7], "sub_1403A88D0")
        self.assertEqual(units["0XEB/01"][7], "sub_140367960")
        self.assertEqual(units["0XD1/02"][8], "U-L3 帧取证")
        self.assertEqual(units["0XEB/00"][8], "U-L3 帧取证")
        self.assertNotEqual(units["0XD1/00"][8], "U-L5 实装")
        self.assertNotEqual(units["0XEB/01"][8], "U-L5 实装")


if __name__ == "__main__":
    unittest.main()
