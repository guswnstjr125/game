#!/usr/bin/env python3
"""IMP-109 (BALANCE-IMPLEMENTATION-01): TP-01·02·24·25·28·29 Python 계약·부정 데이터·범위 검증."""
from __future__ import annotations

import copy
import json
import pathlib
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
import check_design  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
OFFICIAL = ROOT / "DarkLegion" / "OfficialCatalog"
BASELINE_COMMIT = "bdd9c084801ab963baef317130572d6a1244f48a"

# TP-01: E3 승인 수치 (검사기 고정값이 없는 7건 포함 전수 고정)
EXPECTED_E3_ENEMIES = {
    "RD16-N11": (8, 2, 0), "RD16-N12": (10, 3, 0), "RD16-N13": (8, 2, 1),
    "RD16-L1": (16, 3, 1), "RD16-B1": (28, 3, 1),
    "RD16-N21": (14, 4, 0), "RD16-N22": (16, 7, 1), "RD16-N23": (19, 8, 0),
    "RD16-L2": (27, 4, 0), "RD16-B2": (35, 8, 1),
    "RD16-N31": (17, 4, 0), "RD16-N32": (19, 7, 1), "RD16-N33": (14, 8, 0),
    "RD16-L3": (24, 7, 1), "RD16-B3": (40, 9, 1),
    "RD16-N41": (20, 8, 1), "RD16-N42": (18, 4, 0), "RD16-N43": (23, 10, 0),
    "RD16-L4": (30, 9, 1), "RD16-B4": (46, 10, 1),
    "RD16-N51": (23, 7, 1), "RD16-N52": (20, 8, 0), "RD16-N53": (27, 4, 1),
    "RD16-L5": (32, 4, 1), "RD16-B5": (55, 10, 1),
}

EXPECTED_E3_ALLIES = {
    "RD15_M_HOL_NM01": (6, 3, 0),
    "RD15_M_HOL_NM02": (7, 2, 0),
    "RD15_M_HOL_NM14": (9, 2, 1),
    "RD15_M_HOL_TP03": (15, 4, 0),
    "RD15_M_NEC_TP01": (15, 4, 1),
    "RD15_M_NEC_TP02": (16, 4, 2),
    "RD15_M_NEC_TP03": (17, 6, 1),
    "RD15_M_ELE_TP03": (17, 5, 2),
    "RD15_M_BEA_TP03": (16, 7, 1),
}

EXPECTED_E3_BOSS_ENCOUNTERS = {
    "ENC.F1.B1": ["RD16-B1", "RD16-N13"],
    "ENC.F2.B1": ["RD16-B2", "RD16-N21"],
    "ENC.F3.B1": ["RD16-B3", "RD16-N31", "RD16-N33"],
    "ENC.F4.B1": ["RD16-B4", "RD16-N42", "RD16-N43"],
    "ENC.F5.B1": ["RD16-B5", "RD16-N51", "RD16-N52"],
}


def _load_json_rows(table: str) -> dict[str, dict]:
    doc = json.loads((OFFICIAL / f"{table}.json").read_text(encoding="utf-8"))
    return {row["id"]: row for row in doc["rows"]}


def _validate_map(tables_by_file: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in tables_by_file.items()]
        return staging.validate_workbooks(paths)


class Imp109E3DataAndScopeTests(unittest.TestCase):
    """TP-01, TP-02, TP-28, TP-29."""

    def test_tp01_all_56_approved_values_including_7_non_hardcoded_rows(self):
        enemies = _load_json_rows("EnemyDef")
        for eid, (hp, atk, df) in EXPECTED_E3_ENEMIES.items():
            row = enemies[eid]
            self.assertEqual((row["hp"], row["atk"], row["def"]), (hp, atk, df), eid)

        allies = _load_json_rows("AllyMonsterDef")
        for mid, (hp, atk, df) in EXPECTED_E3_ALLIES.items():
            row = allies[mid]
            self.assertEqual((row["hp"], row["atk"], row["def"]), (hp, atk, df), mid)

        effects = _load_json_rows("EffectDef")
        self.assertEqual(effects["EFF.MON.HOL.TP03.A"]["amount"], 3)
        self.assertEqual(effects["EFF.MON.NEC.TP01.A"]["amount"], 1)
        blood = effects["EFF.NEC.BLOOD_MARK"]["branches"][0]["steps"][0]
        self.assertEqual(blood["followUp"]["amount"], 2)
        self.assertEqual(blood["deathTargets"], {
            "DirectAttackCounter": "RecordedDefender",
            "EnemyDirectAttack": "RecordedAttacker",
        })

    def test_tp02_boss_encounters_have_approved_minions_and_empty_queue(self):
        encounters = _load_json_rows("EncounterDef")
        for eid, expected_enemies in EXPECTED_E3_BOSS_ENCOUNTERS.items():
            row = encounters[eid]
            self.assertEqual(row["enemyIds"], expected_enemies, eid)
            self.assertEqual(row["queueEnemyIds"], [], eid)

    def test_tp28_registry_589_and_classes_13_pending(self):
        reg = staging.load_official_registry()
        self.assertEqual(len(reg), 589)
        for idx in range(1, 5):
            self.assertEqual(reg.get(f"RD17-S0{idx}"), "Relic")
            self.assertEqual(reg.get(f"EFF.RELIC.S0{idx}"), "Effect")
        alone = staging.validate_workbooks([STAGING / "classes.xlsx"])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(len(alone["pending_external_references"]), 13)
        full = staging.validate_workbooks(sorted(STAGING.glob("*.xlsx")))
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 1045)

    def test_tp29_catalog_diff_against_baseline_matches_exact_approved_scope(self):
        # 기준 HEAD bdd9c084와 JSON 16종을 필드 단위로 비교한다.
        check_git = subprocess.run(
            ["git", "-C", str(ROOT), "cat-file", "-e", f"{BASELINE_COMMIT}^{{commit}}"],
            capture_output=True, text=True,
        )
        if check_git.returncode != 0:
            self.skipTest(f"baseline commit {BASELINE_COMMIT} not present in shallow clone")

        unchanged_tables = [
            "BossPatternDef", "CardDef", "EventDef", "EvolutionPathDef", "FloorEffectDef",
            "FusionRecipeDef", "MapSlotTemplate", "NodeBuffDef", "PoolDef", "StatusDef",
        ]
        for tbl in unchanged_tables:
            base_raw = subprocess.check_output(
                ["git", "-C", str(ROOT), "show", f"{BASELINE_COMMIT}:DarkLegion/OfficialCatalog/{tbl}.json"],
                text=True, encoding="utf-8",
            )
            curr_raw = (OFFICIAL / f"{tbl}.json").read_text(encoding="utf-8")
            self.assertEqual(curr_raw, base_raw, f"미승인 변경 감지: {tbl}.json")

        # 변경 허용 테이블 6종에서 정확히 56 BD-A + 4 startRelicId + 8 신규 행(Starter Relic 4 + Effect 4)만 바뀐다.
        changed_fields = 0
        added_rows = []
        for tbl in ("ClassDef", "EnemyDef", "EncounterDef", "AllyMonsterDef", "EffectDef", "RelicDef"):
            base_rows = {r["id"]: r for r in json.loads(subprocess.check_output(
                ["git", "-C", str(ROOT), "show", f"{BASELINE_COMMIT}:DarkLegion/OfficialCatalog/{tbl}.json"],
                text=True, encoding="utf-8",
            ))["rows"]}
            curr_rows = _load_json_rows(tbl)
            self.assertEqual(set(base_rows) - set(curr_rows), set(), f"{tbl}: 행 삭제 금지")
            for rid in sorted(set(curr_rows) - set(base_rows)):
                added_rows.append((tbl, rid))
            for rid in sorted(set(base_rows) & set(curr_rows)):
                b, c = base_rows[rid], curr_rows[rid]
                for key in set(b) | set(c):
                    if b.get(key) != c.get(key):
                        changed_fields += 1

        self.assertEqual(sorted(added_rows), sorted([
            ("RelicDef", "RD17-S01"), ("RelicDef", "RD17-S02"), ("RelicDef", "RD17-S03"), ("RelicDef", "RD17-S04"),
            ("EffectDef", "EFF.RELIC.S01"), ("EffectDef", "EFF.RELIC.S02"),
            ("EffectDef", "EFF.RELIC.S03"), ("EffectDef", "EFF.RELIC.S04"),
        ]))
        self.assertEqual(changed_fields, 56 + 4)


class Imp109StarterRelicNegativeSchemaTests(unittest.TestCase):
    """TP-24: 시작 유물 틀린 데이터 8종 Python staging 검사기 거부 증명."""

    @classmethod
    def setUpClass(cls):
        cls.base = {
            "classes.xlsx": read_rows(STAGING / "classes.xlsx"),
            "relics.xlsx": read_rows(STAGING / "relics.xlsx"),
        }

    def run_mutated(self, mutator):
        tables = copy.deepcopy(self.base)
        mutator(tables)
        return _validate_map(tables)

    def test_baseline_classes_and_relics_pass(self):
        rep = self.run_mutated(lambda t: None)
        self.assertTrue(rep["ok"], rep["errors"])

    def test_tp24_all_8_negative_starter_relic_cases_rejected(self):
        cases = [
            # 1) 연결 누락 (startRelicId 제거)
            ("1_missing_startRelicId", lambda t: by_id(t["classes.xlsx"]["ClassDef"])["CLASS.NEC"].pop("startRelicId", None)),
            # 2) 없는 유물 ID
            ("2_unknown_relic_id", lambda t: by_id(t["classes.xlsx"]["ClassDef"])["CLASS.NEC"].__setitem__("startRelicId", "RD17-S99")),
            # 3) 일반 유물 연결
            ("3_normal_relic_as_starter", lambda t: by_id(t["classes.xlsx"]["ClassDef"])["CLASS.NEC"].__setitem__("startRelicId", "RD17-N01")),
            # 4) 두 클래스가 같은 유물
            ("4_duplicate_starter_across_classes", lambda t: by_id(t["classes.xlsx"]["ClassDef"])["CLASS.ELE"].__setitem__("startRelicId", "RD17-S01")),
            # 5) Starter에 poolId 있음
            ("5_starter_with_poolId", lambda t: by_id(t["relics.xlsx"]["RelicDef"])["RD17-S01"].__setitem__("poolId", "POOL.RELIC.NORMAL")),
            # 6) Starter에 eligibleFloors 있음
            ("6_starter_with_eligibleFloors", lambda t: by_id(t["relics.xlsx"]["RelicDef"])["RD17-S01"].__setitem__("eligibleFloors", [1, 2, 3, 4, 5])),
            # 7) 일반 풀에 시작 유물 포함
            ("7_starter_in_normal_pool", lambda t: by_id(t["relics.xlsx"]["PoolDef"])["POOL.RELIC.NORMAL"]["entries"].append("RD17-S01")),
            # 8) 연결되지 않은 시작 유물 (CLASS.HOL을 RD17-S01로 바꾸고 RD17-S04를 고아로 만들거나, S04 미연결)
            ("8_unlinked_starter_relic", lambda t: by_id(t["classes.xlsx"]["ClassDef"])["CLASS.HOL"].__setitem__("startRelicId", "RD17-S02")),
        ]
        for name, mutate in cases:
            with self.subTest(case=name):
                rep = self.run_mutated(mutate)
                self.assertFalse(rep["ok"], f"{name}: 틀린 시작 유물 데이터가 통과했습니다")
                self.assertTrue(len(rep["errors"]) > 0)


class Imp109CheckDesignO2NegativeTests(unittest.TestCase):
    """TP-25: check_design.py o2_official_counts가 시작 유물 4/일반 8/보스 4/합계 16/1:1 연결/풀 제외 위반 시 실제 실패."""

    def _run_o2_with_override(self, overrides: dict[str, list[dict]]) -> list[str]:
        orig_rows = check_design._official_rows
        orig_passes = check_design.passes
        orig_failures = list(check_design.failures)
        try:
            check_design.passes = 0
            check_design.failures = []

            def fake_rows(sheet: str):
                if sheet in overrides:
                    return overrides[sheet]
                return orig_rows(sheet)

            with mock.patch.object(check_design, "_official_rows", side_effect=fake_rows):
                check_design.o2_official_counts()
            return list(check_design.failures)
        finally:
            check_design.passes = orig_passes
            check_design.failures = orig_failures

    def test_tp25_o2_passes_on_product_data_and_fails_on_starter_violations(self):
        self.assertEqual(self._run_o2_with_override({}), [])

        base_relics = check_design._official_rows("RelicDef")
        base_classes = check_design._official_rows("ClassDef")
        base_pools = check_design._official_rows("PoolDef")

        # 1) 분류마다 유물 1개 누락
        for relic_id, kind, want in (("RD17-S04", "시작 유물", 4), ("RD17-N08", "일반 유물", 8), ("RD17-B04", "보스 유물", 4)):
            with self.subTest(missing=relic_id):
                f1 = self._run_o2_with_override({"RelicDef": [r for r in base_relics if r["id"] != relic_id]})
                self.assertIn(f"[FAIL] O2 {kind} | RD-18 §3 / RelicDef | got={want - 1} want={want}", f1)
                self.assertIn("[FAIL] O2 유물 합계 | RD-18 §3 / RelicDef | got=15 want=16", f1)

        # 2) 클래스 시작 유물 중복 연결
        dup_classes = copy.deepcopy(base_classes)
        dup_classes[1]["startRelicId"] = dup_classes[0]["startRelicId"]
        f2 = self._run_o2_with_override({"ClassDef": dup_classes})
        self.assertTrue(any("1:1 연결" in x for x in f2), f2)

        # 3) Starter에 poolId 주입
        pool_starter = copy.deepcopy(base_relics)
        for r in pool_starter:
            if r["id"] == "RD17-S01":
                r["poolId"] = "POOL.RELIC.NORMAL"
        f3 = self._run_o2_with_override({"RelicDef": pool_starter})
        self.assertTrue(any("풀·층 제외" in x for x in f3), f3)

        # 4) POOL.RELIC.NORMAL에 Starter 포함
        polluted_pools = copy.deepcopy(base_pools)
        for p in polluted_pools:
            if p["id"] == "POOL.RELIC.NORMAL":
                entries = json.loads(p["entries"]) if isinstance(p["entries"], str) else list(p["entries"])
                entries.append("RD17-S01")
                p["entries"] = entries
        f4 = self._run_o2_with_override({"PoolDef": polluted_pools})
        self.assertTrue(any("보상 풀 미포함" in x for x in f4), f4)


if __name__ == "__main__":
    unittest.main()
