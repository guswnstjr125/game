#!/usr/bin/env python3
"""IMP-041B (#202) 공식 보스 5종·BossPatternDef 5종·EFF.BOSS 2종 staging 계약 및 RD-18 §6.13 테스트.

기대값은 RD-16 §7~§10, RD-18 부록 §3·§3.2, CONTRACT-FIX-01 승인 계약에서 가져온다.
거부 사례와 자료형 판정(PM-01~06)은 C# Imp041bBossDataContractTests.cs와 1:1 동치다.
정적 데이터·스키마·전달 계약만 검증하며, 실제 전투 실행과 BossStep 변환은 BOSS-RT-01~05 책임이다.
"""
from __future__ import annotations

import copy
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
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
BOSSES = STAGING / "bosses.xlsx"
ENEMIES = STAGING / "enemies.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "bosses.xlsx"


def _step_basic(step: int) -> dict:
    return {"step": step, "stepKind": "BasicAttack", "actionClass": "DirectAttack"}


def _step_poison(step: int) -> dict:
    return {"step": step, "stepKind": "DirectAttackWithEffect", "actionClass": "DirectAttack",
            "effectId": "EFF.BOSS.B2_POISON"}


def _step_summon(step: int, spawn_id: str) -> dict:
    return {"step": step, "stepKind": "Summon", "actionClass": "Summon",
            "spawnEnemyId": spawn_id, "spawnCount": 1, "spawnCombatLimit": 1}


def _step_curse(step: int) -> dict:
    return {"step": step, "stepKind": "CreateCurse", "actionClass": "OtherSpecial",
            "handlerId": "CreateBattleCurse", "curseCardId": "CUR_001", "createCount": 1,
            "curseDestination": "DiscardPile", "curseBattleSafetyCap": 3}


def _step_execute(step: int) -> dict:
    return {"step": step, "stepKind": "ExecuteAttack", "actionClass": "DirectAttack",
            "handlerId": "Execute", "executeThresholdNum": 1, "executeThresholdDen": 2,
            "executeEligibleTarget": "AllyMonsterOnly", "executeFallbackAction": "BasicAttack"}


def _step_phase_aoe(step: int) -> dict:
    return {"step": step, "stepKind": "PhaseAoE", "actionClass": "AllAoE", "rangeType": "AllAoE",
            "effectId": "EFF.BOSS.B5_AOE", "requiredPhase": 1, "discardIfPhasePassed": True}


def _build_steps(custom) -> list[dict]:
    return [custom(s) or _step_basic(s) for s in range(1, 11)]


def _boss_enemy(bid: str, name: str, floor: int, hp: int, atk: int, df: int) -> dict:
    return {"id": bid, "displayName": name, "kind": "Boss", "floor": floor, "hp": hp, "atk": atk, "def": df}


def _boss_pattern(pid: str, name: str, bid: str, floor: int, two_phase: bool, steps: list[dict]) -> dict:
    row = {
        "id": pid, "displayName": name, "kind": "OfficialCycle", "bossId": bid, "floor": floor,
        "postStepsRepeat": "BasicAttack", "recoveryRule": "UndoOnZeroExecution",
        "phaseMode": "TwoPhase" if two_phase else "SinglePhase",
        "steps": steps,
    }
    if two_phase:
        row.update({
            "phaseTransitionCount": 1,
            "phaseTransitionHpThreshold": 25,
            "phaseHandlerId": "BossPhase",
            "phase2EffectId": "EFF.BOSS.B5_AOE",
            "phase2ActionClass": "AllAoE",
            "phase2RangeType": "AllAoE",
            "phase2ReplacePolicy": "NextBasicAttackKeepAfterFixedSteps",
        })
    return row


def approved_boss_tables() -> dict[str, list[dict]]:
    return {
        "EnemyDef": [
            _boss_enemy("RD16-B1", "묘지 파수꾼", 1, 28, 3, 1),
            _boss_enemy("RD16-B2", "독림의 어미", 2, 32, 3, 1),
            _boss_enemy("RD16-B3", "성소의 저주술사", 3, 36, 4, 1),
            _boss_enemy("RD16-B4", "타락한 심판관", 4, 42, 4, 1),
            _boss_enemy("RD16-B5", "심연의 왕", 5, 50, 5, 1),
        ],
        "BossPatternDef": [
            _boss_pattern("BP.BOSS.B1", "묘지 파수꾼 패턴", "RD16-B1", 1, False,
                          _build_steps(lambda s: _step_summon(5, "RD16-N13") if s == 5 else None)),
            _boss_pattern("BP.BOSS.B2", "독림의 어미 패턴", "RD16-B2", 2, False,
                          _build_steps(lambda s: _step_poison(s) if s in (1, 3) else (_step_summon(5, "RD16-N21") if s == 5 else None))),
            _boss_pattern("BP.BOSS.B3", "성소의 저주술사 패턴", "RD16-B3", 3, False,
                          _build_steps(lambda s: _step_curse(s) if s in (2, 4) else (_step_summon(5, "RD16-N31") if s == 5 else None))),
            _boss_pattern("BP.BOSS.B4", "타락한 심판관 패턴", "RD16-B4", 4, False,
                          _build_steps(lambda s: _step_execute(s) if s in (3, 6, 9) else (_step_summon(5, "RD16-N42") if s == 5 else None))),
            _boss_pattern("BP.BOSS.B5", "심연의 왕 패턴", "RD16-B5", 5, True,
                          _build_steps(lambda s: _step_phase_aoe(4) if s == 4 else (_step_summon(6, "RD16-N51") if s == 6 else None))),
        ],
        "EffectDef": [
            {
                "id": "EFF.BOSS.B2_POISON",
                "displayName": "독림의 어미 · 직접 공격 대상 아군 몬스터 Poison 2",
                "kind": "ApplyStatus", "amount": 2, "statusId": "STATUS_POISON",
                "triggerEvent": "OnOwnDirectAttack", "targetScope": "AttackTargetMonster",
            },
            {
                "id": "EFF.BOSS.B5_AOE",
                "displayName": "심연의 왕 · 페이즈별 전체 광역 피해 4",
                "kind": "Damage", "amount": 4,
                "triggerEvent": "BossPhaseAoEAction",
                "targetScope": "LivingAlliesAndPlayerInSpawnOrder",
                "sourceFilter": "EnemyAreaDamageNoCounter",
            },
        ],
    }


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class BossWorkbookContractTests(unittest.TestCase):
    def test_g01_g02_12_rows_and_50_steps_match_approved_contract(self):
        self.assertTrue(BOSSES.exists(), "bosses.xlsx 파일이 없습니다.")
        wb = read_rows(BOSSES)
        expected = approved_boss_tables()
        self.assertEqual(set(wb), {"EnemyDef", "BossPatternDef", "EffectDef"})
        self.assertEqual([len(wb[t]) for t in ("EnemyDef", "BossPatternDef", "EffectDef")], [5, 5, 2])
        for table in ("EnemyDef", "BossPatternDef", "EffectDef"):
            self.assertEqual(by_id(wb[table]), by_id(expected[table]), table)
        self.assertEqual(sum(len(r["steps"]) for r in wb["BossPatternDef"]), 50)

    def test_g14_staging_alone_9_internal_8_pending(self):
        self.assertTrue(BOSSES.exists(), "bosses.xlsx 파일이 없습니다.")
        alone = staging.validate_workbooks([BOSSES])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["table_counts"], {"EnemyDef": 5, "BossPatternDef": 5, "EffectDef": 2})
        self.assertEqual(alone["resolved_internal_references"], 9)
        self.assertEqual(
            sorted((p["target_id"], p["owner_domain"]) for p in alone["pending_external_references"]),
            sorted([
                ("RD16-N13", "enemies.xlsx"), ("RD16-N21", "enemies.xlsx"), ("RD16-N31", "enemies.xlsx"),
                ("RD16-N42", "enemies.xlsx"), ("RD16-N51", "enemies.xlsx"),
                ("CUR_001", "cards-common.xlsx"), ("CUR_001", "cards-common.xlsx"),
                ("STATUS_POISON", "statuses-buffs.xlsx"),
            ]),
        )

    def test_g14_full_15_files_566_rows_883_resolved_0_pending(self):
        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-041C: encounters.xlsx 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 566 + 25 + 53 + 20)  # IMP-041C: EncounterDef 25, IMP-043B: EventDef 8 + MapSlotTemplate 45
        c = full["table_counts"]
        self.assertEqual(
            (c["EnemyDef"], c["BossPatternDef"], c["EffectDef"], c["CardDef"], c["AllyMonsterDef"], c["PoolDef"]),
            (25, 5, 205, 192, 100, 16),
        )
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 883 + 66 + 49 + 6 + 30)  # IMP-041C: 인카운터 원소 66 = 949, IMP-043B: + run-events 참조 49 = 998, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6

    def test_pm01_strict_numeric_and_bool_types_match_csharp(self):
        # 정상 정수 1 및 JSON 숫자 정규화 1.0 허용
        ok_tables = approved_boss_tables()
        ok_tables["BossPatternDef"][0]["steps"][4]["spawnCount"] = 1.0
        ok = validate_tables({DOM: ok_tables})
        self.assertTrue(ok["ok"], ok["errors"])

        for name, bad in [
            ("float 1.5", 1.5), ("bool True", True), ("string '1'", "1"),
            ("None", None), ("list [1]", [1]), ("dict {}", {}),
        ]:
            t = approved_boss_tables()
            t["BossPatternDef"][0]["steps"][4]["spawnCount"] = bad
            rep = validate_tables({DOM: t})
            self.assertFalse(rep["ok"], name)
            self.assertTrue(has_error(rep, f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].spawnCount"), f"{name}: {rep['errors']}")

        for bad_bool in (1, 1.0, "true", None, []):
            t = approved_boss_tables()
            t["BossPatternDef"][4]["steps"][3]["discardIfPhasePassed"] = bad_bool
            rep = validate_tables({DOM: t})
            self.assertFalse(rep["ok"])
            self.assertTrue(has_error(rep, f"{DOM}/BossPatternDef/BP.BOSS.B5.steps[3].discardIfPhasePassed"), rep["errors"])

    def test_pm02_loaded_domain_missing_target_is_invalid_reference_not_pending(self):
        enemies = read_rows(ENEMIES)
        enemies["EnemyDef"] = [r for r in enemies["EnemyDef"] if r["id"] != "RD16-N13"]
        rep = validate_tables({DOM: approved_boss_tables(), "enemies.xlsx": enemies})
        self.assertFalse(rep["ok"])
        self.assertTrue(has_error(rep, f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].spawnEnemyId"), rep["errors"])
        self.assertFalse(any(p["target_id"] == "RD16-N13" for p in rep["pending_external_references"]))

        t = approved_boss_tables()
        t["BossPatternDef"][0]["steps"][4]["spawnEnemyId"] = "RD16-N99"
        rep2 = validate_tables({DOM: t})
        self.assertFalse(rep2["ok"])
        self.assertTrue(has_error(rep2, f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].spawnEnemyId"), rep2["errors"])
        self.assertFalse(any(p["target_id"] == "RD16-N99" for p in rep2["pending_external_references"]))

    def test_g03_to_g12_all_rejection_cases(self):
        def edit(fn):
            t = approved_boss_tables()
            fn(t)
            return validate_tables({DOM: t})

        cases = [
            ("B1 hp tampered", lambda t: t["EnemyDef"][0].__setitem__("hp", 29), f"{DOM}/EnemyDef/RD16-B1.hp"),
            ("B1 taunt forbidden", lambda t: t["EnemyDef"][0].__setitem__("taunt", "Defensive"), f"{DOM}/EnemyDef/RD16-B1.taunt"),
            ("B1 attackCount forbidden", lambda t: t["EnemyDef"][0].__setitem__("attackCount", 1), f"{DOM}/EnemyDef/RD16-B1.attackCount"),
            ("unregistered RD16-B6", lambda t: t["EnemyDef"].append(_boss_enemy("RD16-B6", "임의", 5, 50, 5, 1)), f"{DOM}/EnemyDef/RD16-B6.id"),
            ("steps len 9", lambda t: t["BossPatternDef"][0]["steps"].pop(), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps"),
            ("step duplicate", lambda t: t["BossPatternDef"][0]["steps"][2].__setitem__("step", 2), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[2].step"),
            ("step reversed", lambda t: (t["BossPatternDef"][0]["steps"][0].__setitem__("step", 2), t["BossPatternDef"][0]["steps"][1].__setitem__("step", 1)), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[0].step"),
            ("non-object step", lambda t: t["BossPatternDef"][0]["steps"].__setitem__(0, "BasicAttack"), f"{DOM}/BossPatternDef:2 steps"),
            ("unknown nested key", lambda t: t["BossPatternDef"][0]["steps"][0].__setitem__("extra", 1), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[0].extra"),
            ("nested summonEnemyId", lambda t: t["BossPatternDef"][0]["steps"][4].__setitem__("summonEnemyId", "RD16-N13"), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].summonEnemyId"),
            ("nested effectIds", lambda t: t["BossPatternDef"][0]["steps"][0].__setitem__("effectIds", ["EFF.BOSS.B2_POISON"]), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[0].effectIds"),
            ("top-level effectId on OfficialCycle", lambda t: t["BossPatternDef"][0].__setitem__("effectId", "EFF.BOSS.B2_POISON"), f"{DOM}/BossPatternDef/BP.BOSS.B1.effectId"),
            ("B1 SinglePhase gets phaseTransitionCount", lambda t: t["BossPatternDef"][0].__setitem__("phaseTransitionCount", 1), f"{DOM}/BossPatternDef/BP.BOSS.B1.phaseTransitionCount"),
            ("B5 missing phaseHandlerId", lambda t: t["BossPatternDef"][4].pop("phaseHandlerId"), f"{DOM}/BossPatternDef/BP.BOSS.B5.phaseHandlerId"),
            ("B2 refs B5 effect", lambda t: t["BossPatternDef"][1]["steps"][0].__setitem__("effectId", "EFF.BOSS.B5_AOE"), f"{DOM}/BossPatternDef/BP.BOSS.B2.steps[0].effectId"),
            ("B2 refs EFF.ENE", lambda t: t["BossPatternDef"][1]["steps"][0].__setitem__("effectId", "EFF.ENE.N21"), f"{DOM}/BossPatternDef/BP.BOSS.B2.steps[0].effectId"),
            ("B2 handler in effectId", lambda t: t["BossPatternDef"][1]["steps"][0].__setitem__("effectId", "Execute"), f"{DOM}/BossPatternDef/BP.BOSS.B2.steps[0].effectId"),
            ("B3 CUR_002 rejected", lambda t: t["BossPatternDef"][2]["steps"][1].__setitem__("curseCardId", "CUR_002"), f"{DOM}/BossPatternDef/BP.BOSS.B3.steps[1].curseCardId"),
            ("B3 DrawPile rejected", lambda t: t["BossPatternDef"][2]["steps"][1].__setitem__("curseDestination", "DrawPile"), f"{DOM}/BossPatternDef/BP.BOSS.B3.steps[1].curseDestination"),
            ("B4 bad handlerId", lambda t: t["BossPatternDef"][3]["steps"][2].__setitem__("handlerId", "Sacrifice"), f"{DOM}/BossPatternDef/BP.BOSS.B4.steps[2].handlerId"),
            ("B1 summons floor 2 N21", lambda t: t["BossPatternDef"][0]["steps"][4].__setitem__("spawnEnemyId", "RD16-N21"), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].spawnEnemyId"),
            ("B1 summons elite L1", lambda t: t["BossPatternDef"][0]["steps"][4].__setitem__("spawnEnemyId", "RD16-L1"), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[4].spawnEnemyId"),
            ("F89 floor 1 nested AllAoE", lambda t: t["BossPatternDef"][0]["steps"].__setitem__(3, _step_phase_aoe(4)), f"{DOM}/BossPatternDef/BP.BOSS.B1.steps[3].rangeType"),
            ("missing BP.BOSS.B3", lambda t: t["BossPatternDef"].pop(2), f"{DOM}/BossPatternDef/BP.BOSS.B3.id"),
            ("missing EFF.BOSS.B5_AOE", lambda t: t["EffectDef"].pop(1), f"{DOM}/EffectDef/EFF.BOSS.B5_AOE.id"),
            ("B5_AOE borrows OnOwnDirectAttack", lambda t: t["EffectDef"][1].__setitem__("triggerEvent", "OnOwnDirectAttack"), f"{DOM}/EffectDef/EFF.BOSS.B5_AOE.triggerEvent"),
        ]
        for name, fn, prefix in cases:
            rep = edit(fn)
            self.assertFalse(rep["ok"], name)
            self.assertTrue(has_error(rep, prefix), f"{name}: expected {prefix}\n{rep['errors']}")

    def test_g15_exporter_steps_parsing_and_guards(self):
        # 1) BossPatternDef.steps JSON object array parses preserving order & types
        with tempfile.TemporaryDirectory() as tmp:
            wb_path = write_tables(pathlib.Path(tmp) / DOM, approved_boss_tables())
            wb = openpyxl.load_workbook(wb_path, read_only=True)
            try:
                rows, _ = exporter.catalog_rows(wb["BossPatternDef"], f"{DOM}/BossPatternDef")
            finally:
                wb.close()
            self.assertEqual(len(rows), 5)
            self.assertIsInstance(rows[4]["steps"], list)
            self.assertEqual(len(rows[4]["steps"]), 10)
            self.assertEqual(rows[4]["steps"][3]["effectId"], "EFF.BOSS.B5_AOE")
            self.assertIs(rows[4]["steps"][3]["discardIfPhasePassed"], True)

        # 2) steps outside BossPatternDef rejected
        with tempfile.TemporaryDirectory() as tmp:
            bad = approved_boss_tables()
            bad["EnemyDef"][0]["steps"] = [_step_basic(1)]
            wb_path = write_tables(pathlib.Path(tmp) / DOM, bad)
            wb = openpyxl.load_workbook(wb_path, read_only=True)
            try:
                with self.assertRaises(ValueError) as ctx:
                    exporter.catalog_rows(wb["EnemyDef"], f"{DOM}/EnemyDef")
            finally:
                wb.close()
            self.assertIn("steps", str(ctx.exception))

        # 3) non-string steps cell, duplicate JSON key, non-object element rejected
        for label, cell_val in [
            ("non-string int", 123),
            ("duplicate JSON key", '[{"step":1,"step":2,"stepKind":"BasicAttack","actionClass":"DirectAttack"}]'),
            ("non-object item", '["BasicAttack"]'),
        ]:
            with tempfile.TemporaryDirectory() as tmp:
                p = pathlib.Path(tmp) / "bad.xlsx"
                wb = openpyxl.Workbook()
                ws = wb.active
                ws.title = "BossPatternDef"
                ws.append(["id", "displayName", "kind", "bossId", "steps"])
                ws.append(["BP.BOSS.B1", "시험", "OfficialCycle", "RD16-B1", cell_val])
                wb.save(p)
                wb.close()
                wb2 = openpyxl.load_workbook(p, read_only=True)
                try:
                    with self.assertRaises(ValueError, msg=label):
                        exporter.catalog_rows(wb2["BossPatternDef"], "bad.xlsx/BossPatternDef")
                finally:
                    wb2.close()


if __name__ == "__main__":
    unittest.main()
