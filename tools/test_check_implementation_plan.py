import copy
import json
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_implementation_plan as cip


class CheckImplementationPlanTests(unittest.TestCase):
    def setUp(self):
        self.manifest = json.loads((cip.DATA / "baseline-manifest.json").read_bytes())
        self.data = cip.load_data()

    def test_current_plan_passes_all_data_and_doc_checks(self):
        cip.validate(self.data, self.manifest)

    def test_counts_match_revision_ms08_targets(self):
        counts = self.manifest["baseline_counts"]
        self.assertEqual(counts["historical_product"], 159)
        self.assertEqual(counts["product"], 151)
        self.assertEqual(counts["absorbed_product"], 8)
        self.assertEqual(counts["completed"], 113)
        self.assertEqual(counts["milestones"]["MS-08"], 7)
        self.assertEqual(counts["absorbed_milestones"], {"MS-08": 8})
        self.assertEqual(counts["product_dependencies"], 366)
        self.assertEqual(counts["external_dependencies"], 18)
        self.assertEqual(len(self.manifest["approved_rc_contracts"]), 32)

    def test_rejects_absorbed_item_marked_completed(self):
        manifest = copy.deepcopy(self.manifest)
        manifest["completed_products"]["IMP-059B"] = "MS-08"
        manifest["baseline_counts"]["completed"] = 114
        with self.assertRaises(ValueError) as ctx:
            cip.validate(self.data, manifest)
        self.assertIn("DATA-16", str(ctx.exception))

    def test_rejects_self_loop_in_product_dependencies(self):
        data = copy.deepcopy(self.data)
        raw = data["product-dependencies.csv"].decode("utf-8")
        raw = raw.replace("IMP-096,\n", "IMP-096,IMP-096\n", 1)
        data["product-dependencies.csv"] = raw.encode("utf-8")
        manifest = copy.deepcopy(self.manifest)
        manifest["baseline_counts"]["product_dependencies"] = 367
        with self.assertRaises(ValueError) as ctx:
            cip.validate(data, manifest)
        self.assertIn("DATA-05", str(ctx.exception))

    def test_rejects_reference_to_absorbed_item_in_product_dependencies(self):
        data = copy.deepcopy(self.data)
        raw = data["product-dependencies.csv"].decode("utf-8")
        raw = raw.replace("IMP-096,\n", "IMP-096,IMP-081\n", 1)
        data["product-dependencies.csv"] = raw.encode("utf-8")
        manifest = copy.deepcopy(self.manifest)
        manifest["baseline_counts"]["product_dependencies"] = 367
        with self.assertRaises(ValueError) as ctx:
            cip.validate(data, manifest)
        self.assertIn("DATA-05", str(ctx.exception))

    def test_rejects_rc_ui30_claiming_historical_original_present(self):
        data = copy.deepcopy(self.data)
        for e in data["rc-mapping.json"]["entries"]:
            if e["group_id"] == "RC-UI30":
                e["approved_contract"]["historical_original_present"] = True
        with self.assertRaises(ValueError) as ctx:
            cip.validate(data, self.manifest)
        self.assertIn("RC-UI30", str(ctx.exception))

    def test_rejects_absorbed_item_mapping_to_non_same_milestone(self):
        data = copy.deepcopy(self.data)
        manifest = copy.deepcopy(self.manifest)
        manifest["absorbed_products"]["IMP-081"] = "IMP-065"
        for item in data["work-items.json"]["items"]:
            if item["id"] == "IMP-081":
                item["absorbed_into"] = "IMP-065"
        with self.assertRaises(ValueError) as ctx:
            cip.validate(data, manifest)
        self.assertIn("흡수 매핑", str(ctx.exception))


if __name__ == "__main__":
    unittest.main()
