"""IMP-037C FIX-02: 공식 Excel/JSON 일치 검증 회귀."""
from __future__ import annotations

import hashlib
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).parent))
from test_export_game_data import write_official_fixture, ENV, TABLES  # noqa: E402

CHECKER = pathlib.Path(__file__).with_name("official_catalog_excel_check.py")
EXPORTER = pathlib.Path(__file__).with_name("export_game_data.py")
REPO = CHECKER.parent.parent


def sha256(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


class OfficialCatalogExcelCheckTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.workbook = self.root / "OfficialCatalog.xlsx"
        self.output = self.root / "OfficialCatalog"
        write_official_fixture(self.workbook)
        result = subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook),
             "--out", str(self.output)],
            capture_output=True, text=True, encoding="utf-8", timeout=180, env=ENV,
        )
        self.assertEqual(result.returncode, 0, result.stderr)

    def run_check(self, workbook=None, output=None):
        return subprocess.run(
            [sys.executable, str(CHECKER),
             "--input", str(workbook or self.workbook),
             "--out", str(output or self.output)],
            cwd=str(REPO), capture_output=True, text=True, encoding="utf-8",
            errors="replace", timeout=180, env=ENV,
        )

    def test_matching_excel_json_passes_and_preserves_hashes(self):
        before_book = sha256(self.workbook)
        before_json = {p.name: sha256(p) for p in sorted(self.output.glob("*.json"))}
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
        self.assertEqual(before_book, sha256(self.workbook))
        after_json = {p.name: sha256(p) for p in sorted(self.output.glob("*.json"))}
        self.assertEqual(before_json, after_json)

    def test_numeric_mismatch_fails(self):
        card = self.output / "CardDef.json"
        payload = json.loads(card.read_text(encoding="utf-8"))
        # 스키마상 유효한 수치만 바꿔 Excel과 불일치시킨다.
        for row in payload["rows"]:
            if row.get("id") == "RD15_C_S001":
                row["cost"] = float(row["cost"]) + 1
                break
        card.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        result = self.run_check()
        self.assertNotEqual(result.returncode, 0, "Excel/JSON 수치 불일치는 실패해야 한다")

    def test_missing_workbook_fails(self):
        missing = self.root / "missing.xlsx"
        result = self.run_check(workbook=missing)
        self.assertNotEqual(result.returncode, 0)

    def test_partial_json_fails(self):
        (self.output / "CardDef.json").unlink()
        result = self.run_check()
        self.assertNotEqual(result.returncode, 0)

    def test_catalog_check_gate_blocks_mismatch(self):
        card = self.output / "CardDef.json"
        payload = json.loads(card.read_text(encoding="utf-8"))
        for row in payload["rows"]:
            if row.get("id") == "RD15_C_S001":
                row["cost"] = float(row["cost"]) + 1
                break
        card.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        result = subprocess.run(
            ["dotnet", "run", "--project", str(REPO / "tools" / "dotnet" / "DarkLegion.CatalogCheck"),
             "--verbosity", "quiet", "--", "--gate", str(self.output), "development",
             "--workbook", str(self.workbook)],
            cwd=str(REPO), capture_output=True, text=True, encoding="utf-8",
            errors="replace", timeout=180, env=dict(ENV, DARKLEGION_REPO_ROOT=str(REPO)),
        )
        self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()
