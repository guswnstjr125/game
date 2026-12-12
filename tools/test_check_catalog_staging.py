#!/usr/bin/env python3
"""MS-05 도메인별 staging Excel 검증기(check_catalog_staging.py) 및 ARRAY_FIELDS 회귀 테스트."""
from __future__ import annotations

import json
import pathlib
import sys
import tempfile
import unittest

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
import export_game_data as exporter  # noqa: E402


def write_xlsx(path: pathlib.Path, sheets: dict[str, tuple[list[str], list[list]]]) -> pathlib.Path:
    wb = openpyxl.Workbook()
    first = True
    for name, (headers, rows) in sheets.items():
        ws = wb.active if first else wb.create_sheet(title=name)
        ws.title = name
        first = False
        ws.append(headers)
        for r in rows:
            ws.append(r)
    wb.save(path)
    wb.close()
    return path


def valid_relics_sheets() -> dict[str, tuple[list[str], list[list]]]:
    effect_headers = ["id", "displayName", "kind", "applicationMode", "amount", "statusId", "curseCardId", "minFinalDamage"]
    effect_rows = [
        ["EFF.RELIC.N01", "뼈 부적 효과", "Shield", "Grant", 4, None, None, None],
        ["EFF.RELIC.N02", "메마른 샘 효과", "CrystalRefund", "Grant", 1, None, None, None],
        ["EFF.RELIC.N03", "낡은 지도 효과", "Draw", "Grant", 1, None, None, None],
        ["EFF.RELIC.N04", "가시 반지 효과", "DirectAttackModify", "ModifyDelta", 1, None, None, None],
        ["EFF.RELIC.N05", "철 파편 효과", "Shield", "ModifyDelta", 1, None, None, None],
        ["EFF.RELIC.N06", "독안개 병 효과", "ApplyStatus", "ModifyDelta", 1, "STATUS_POISON", None, None],
        ["EFF.RELIC.N07", "재의 주머니 효과", "Draw", "Grant", 1, None, None, None],
        ["EFF.RELIC.N08", "상점 인장 효과", "ShopRefreshFree", "Grant", 0, None, None, None],
        ["EFF.RELIC.B01", "묘지 열쇠 효과", "IncomingFlatReduction", "ModifyDelta", 1, None, None, 1],
        ["EFF.RELIC.B02", "해독 이끼 효과", "RemoveStatus", "Grant", 1, "STATUS_POISON", None, None],
        ["EFF.RELIC.B03", "봉인 주머니 효과", "Exhaust", "Grant", 1, None, "CUR_001", None],
        ["EFF.RELIC.B04", "왕관 파편 효과", "Shield", "Grant", 4, None, None, None],
    ]
    relic_headers = ["id", "displayName", "kind", "poolId", "effectId", "limitScope", "limitCount", "successRule", "eligibleFloors"]
    relic_rows = [
        ["RD17-N01", "뼈 부적", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N01", "Combat", 1, "ActualShieldGainAtLeastOne", "[1,2,3,4,5]"],
        ["RD17-N02", "메마른 샘", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N02", "Combat", 1, "ActualCrystalRefundAtLeastOne", "[1,2,3,4,5]"],
        ["RD17-N03", "낡은 지도", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N03", "Combat", 1, "CardEnteredHand", "[1,2,3,4,5]"],
        ["RD17-N04", "가시 반지", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N04", "Round", 1, "BaseDamageModifierApplied", "[1,2,3,4,5]"],
        ["RD17-N05", "철 파편", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N05", "Round", 1, "ActualShieldDeltaAtLeastOne", "[1,2,3,4,5]"],
        ["RD17-N06", "독안개 병", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N06", "Combat", 1, "ActualPoisonDeltaAtLeastOne", "[1,2,3,4,5]"],
        ["RD17-N07", "재의 주머니", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N07", "Combat", 1, "CardEnteredHand", "[1,2,3,4,5]"],
        ["RD17-N08", "상점 인장", "Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N08", "Visit", 1, "ShopRefreshExecuted", "[1,2,3,4,5]"],
        ["RD17-B01", "묘지 열쇠", "Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B01", "Combat", 1, "FlatReductionApplied", "[1,2,3,4]"],
        ["RD17-B02", "해독 이끼", "Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B02", "Combat", 1, "ActualPoisonReducedByOne", "[1]"],
        ["RD17-B03", "봉인 주머니", "Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B03", "Combat", 1, "CurseCardExhausted", "[1,2]"],
        ["RD17-B04", "왕관 파편", "Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B04", "Combat", 1, "ActualShieldGainAtLeastOne", "[1,2,3,4]"],
    ]
    pool_headers = ["id", "displayName", "kind", "entries"]
    pool_rows = [
        ["POOL.RELIC.NORMAL", "일반 유물 풀", "Relic", json.dumps([f"RD17-N0{i}" for i in range(1, 9)])],
        ["POOL.RELIC.BOSS", "보스 유물 풀", "Relic", json.dumps([f"RD17-B0{i}" for i in range(1, 5)])],
    ]
    return {
        "RelicDef": (relic_headers, relic_rows),
        "EffectDef": (effect_headers, effect_rows),
        "PoolDef": (pool_headers, pool_rows),
    }


class CatalogStagingTests(unittest.TestCase):
    def test_official_registry_reads_rd18_appendix_ids(self):
        reg = staging.load_official_registry()
        for i in range(1, 9):
            self.assertEqual(reg.get(f"RD17-N0{i}"), "Relic")
            self.assertEqual(reg.get(f"EFF.RELIC.N0{i}"), "Effect")
        for i in range(1, 5):
            self.assertEqual(reg.get(f"RD17-B0{i}"), "Relic")
            self.assertEqual(reg.get(f"EFF.RELIC.B0{i}"), "Effect")
        self.assertEqual(reg.get("STATUS_POISON"), "Status")
        self.assertEqual(reg.get("CUR_001"), "Card")
        self.assertIn("eligibleFloors", exporter.ARRAY_FIELDS.get("RelicDef", set()))

    def test_valid_relics_staging_xlsx_passes_and_tracks_pending_externals(self):
        with tempfile.TemporaryDirectory() as td:
            wb = write_xlsx(pathlib.Path(td) / "relics.xlsx", valid_relics_sheets())
            rep = staging.validate_workbooks([wb])
            self.assertTrue(rep["ok"], rep["errors"])
            self.assertFalse(rep["is_full_official_catalog"])
            self.assertEqual(len(rep["pending_external_references"]), 3)
            targets = {(p["source_id"], p["target_id"], p["owner_domain"]) for p in rep["pending_external_references"]}
            self.assertEqual(targets, {
                ("EFF.RELIC.N06", "STATUS_POISON", "statuses-buffs.xlsx"),
                ("EFF.RELIC.B02", "STATUS_POISON", "statuses-buffs.xlsx"),
                ("EFF.RELIC.B03", "CUR_001", "cards-common.xlsx"),
            })

    def test_rejects_formula_cell_ownership_conflict_and_invalid_boss_floor(self):
        with tempfile.TemporaryDirectory() as td:
            # 1) formula cell rejected
            s1 = valid_relics_sheets()
            s1["EffectDef"][1][0][4] = "=2+2"
            wb1 = write_xlsx(pathlib.Path(td) / "relics.xlsx", s1)
            rep1 = staging.validate_workbooks([wb1])
            self.assertFalse(rep1["ok"])

            # 2) boss floor 5 rejected
            s2 = valid_relics_sheets()
            s2["RelicDef"][1][8][8] = "[1,2,3,4,5]"
            wb2 = write_xlsx(pathlib.Path(td) / "relics.xlsx", s2)
            rep2 = staging.validate_workbooks([wb2])
            self.assertFalse(rep2["ok"])

            # 3) ownership conflict across domains rejected
            wb_ok = write_xlsx(pathlib.Path(td) / "relics.xlsx", valid_relics_sheets())
            wb_other = write_xlsx(pathlib.Path(td) / "statuses-buffs.xlsx", {
                "EffectDef": (["id", "displayName", "kind", "amount"], [["EFF.RELIC.N01", "충돌", "Shield", 4]])
            })
            rep3 = staging.validate_workbooks([wb_ok, wb_other])
            self.assertFalse(rep3["ok"])
            self.assertTrue(any("소유권 충돌" in e for e in rep3["errors"]))


if __name__ == "__main__":
    unittest.main()
