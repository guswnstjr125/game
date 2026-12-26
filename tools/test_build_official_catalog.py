"""build_official_catalog.py 단위·통합 테스트 (IMP-044 EXEC-B / TEST-01)."""
from __future__ import annotations

import json
import pathlib
import sys
import tempfile
import unittest

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import build_official_catalog  # noqa: E402
import export_game_data  # noqa: E402
import official_catalog_excel_check  # noqa: E402

EXPECTED_COUNTS = {
    "CardDef": 192,
    "AllyMonsterDef": 100,
    "EnemyDef": 25,
    "EncounterDef": 25,
    "BossPatternDef": 5,
    "EffectDef": 205,
    "PoolDef": 16,
    "ClassDef": 4,
    "StatusDef": 8,
    "RelicDef": 12,
    "EvolutionPathDef": 8,
    "FusionRecipeDef": 7,
    "FloorEffectDef": 1,
    "NodeBuffDef": 3,
    "EventDef": 8,
    "MapSlotTemplate": 45,
}


class BuildOfficialCatalogTests(unittest.TestCase):
    def test_staging_17_files_collect_644_rows_998_resolved_0_pending(self):
        staging = ROOT / "DarkLegion" / "CatalogStaging"
        files = sorted(staging.glob("*.xlsx"))
        self.assertEqual(len(files), 17)

        headers, rows, report = build_official_catalog.collect_staging_tables(staging)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["pending_external_references"], [])
        self.assertEqual(report["resolved_internal_references"], 998 + 6 + 30)  # FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        self.assertEqual(len(rows), 16)
        actual_counts = {t: len(rows[t]) for t in export_game_data.CATALOG_TABLES}
        self.assertEqual(actual_counts, EXPECTED_COUNTS)
        self.assertEqual(sum(actual_counts.values()), 664)

        # 모든 테이블이 ID 서수(Ordinal) 정렬되어 있는지 확인
        for table, table_rows in rows.items():
            ids = [r["id"] for r in table_rows]
            self.assertEqual(ids, sorted(ids), f"{table} is not deterministically sorted by id")
            self.assertEqual(len(ids), len(set(ids)), f"{table} has duplicate ids")
            self.assertEqual(headers[table][0], "id")

    def test_product_official_catalog_matches_staging_and_json_16(self):
        xlsx = ROOT / "DarkLegion" / "OfficialCatalog.xlsx"
        json_dir = ROOT / "DarkLegion" / "OfficialCatalog"
        self.assertTrue(xlsx.is_file())
        self.assertTrue(json_dir.is_dir())

        rc = build_official_catalog.main(["--check", "--xlsx-only"])
        self.assertEqual(rc, 0)
        rc_match = official_catalog_excel_check.verify(xlsx, json_dir)
        self.assertEqual(rc_match, 0)

        json_files = sorted(p.name for p in json_dir.glob("*.json"))
        self.assertEqual(len(json_files), 16)
        total = 0
        for table, expected in EXPECTED_COUNTS.items():
            doc = json.loads((json_dir / f"{table}.json").read_text(encoding="utf-8"))
            self.assertEqual(len(doc["rows"]), expected, f"{table}.json row count mismatch")
            total += len(doc["rows"])
        self.assertEqual(total, 664)

    def test_deterministic_rebuild_and_drift_detection(self):
        staging = ROOT / "DarkLegion" / "CatalogStaging"
        headers, rows, _ = build_official_catalog.collect_staging_tables(staging)
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = pathlib.Path(tmp)
            a = tmp_path / "a.xlsx"
            b = tmp_path / "b.xlsx"
            build_official_catalog.write_official_workbook(a, headers, rows)
            build_official_catalog.write_official_workbook(b, headers, rows)
            self.assertEqual(build_official_catalog.compare_workbook(a, headers, rows), [])
            self.assertEqual(build_official_catalog.compare_workbook(b, headers, rows), [])

            # 셀 하나를 변조하면 --check가 즉시 감지
            wb = openpyxl.load_workbook(b)
            wb["ClassDef"].cell(row=2, column=2, value="변조")
            wb.save(b)
            diffs = build_official_catalog.compare_workbook(b, headers, rows)
            self.assertTrue(len(diffs) > 0)


if __name__ == "__main__":
    unittest.main()
