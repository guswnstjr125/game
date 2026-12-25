#!/usr/bin/env python3
"""IMP-041C (#203) 공식 전투 인카운터 25종 staging 계약 및 RD-18 §6.14 테스트.

기대값은 RD-16 §5, RD-18 §9·부록 §4, EXEC-01 승인 계약(D-1 A·D-2a 수정 A·D-2b A·D-3 A)에서 가져온다.
거부 사례 표(구조·생성 제한·정확값·자료형)는 C# Imp041cEncounterDataContractTests.cs와 1:1 동치다
(C# 전체 카탈로그·C# staging·Python staging 3경로 일치, PM-05).
정적 데이터·스키마·전달 계약만 검증한다. 공식 EncounterDef의 실제 전투 초기화·충원·소환 실행은
ENC-RT-A·ENEMY-RT·BOSS-RT (OWNER-UNRESOLVED, IMP-041C 직후 통합 검토·IMP-044 전 해결) 책임이다.
"""
from __future__ import annotations

import copy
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
ENCOUNTERS = STAGING / "encounters.xlsx"
ENEMIES = STAGING / "enemies.xlsx"
BOSSES = STAGING / "bosses.xlsx"
DOM = "encounters.xlsx"
STRUCT_TAG = "RD-04"
EXACT_TAG = "공식 인카운터"

# RD-16 §5 = RD-18 부록 §4 (D-1: Boss는 enemyIds[0] 본체 + 시작 하수인, D-2a: enemyIds 초기 활성·queueEnemyIds 초기 대기 명시)
_OFFICIAL = [
    ("ENC.F1.N1", 1, "Normal", ["N11"], []),
    ("ENC.F1.N2", 1, "Normal", ["N12"], []),
    ("ENC.F1.N3", 1, "Normal", ["N11", "N11"], []),
    ("ENC.F1.E1", 1, "Elite", ["L1", "N13"], ["N11"]),
    ("ENC.F1.B1", 1, "Boss", ["B1", "N13"], []),
    ("ENC.F2.N1", 2, "Normal", ["N21"], []),
    ("ENC.F2.N2", 2, "Normal", ["N21", "N22"], []),
    ("ENC.F2.N3", 2, "Normal", ["N23", "N22"], ["N21", "N21"]),
    ("ENC.F2.E1", 2, "Elite", ["L2", "N21"], ["N22"]),
    ("ENC.F2.B1", 2, "Boss", ["B2", "N21"], []),
    ("ENC.F3.N1", 3, "Normal", ["N31", "N33"], []),
    ("ENC.F3.N2", 3, "Normal", ["N32", "N31"], ["N33", "N31"]),
    ("ENC.F3.N3", 3, "Normal", ["N33", "N32"], ["N31", "N31"]),
    ("ENC.F3.E1", 3, "Elite", ["L3", "N32"], ["N31"]),
    ("ENC.F3.B1", 3, "Boss", ["B3", "N31", "N33"], []),
    ("ENC.F4.N1", 4, "Normal", ["N42", "N41"], []),
    ("ENC.F4.N2", 4, "Normal", ["N43", "N42"], ["N41", "N42"]),
    ("ENC.F4.N3", 4, "Normal", ["N41", "N43"], ["N42", "N41"]),
    ("ENC.F4.E1", 4, "Elite", ["L4", "N41"], ["N42"]),
    ("ENC.F4.B1", 4, "Boss", ["B4", "N42", "N43"], []),
    ("ENC.F5.N1", 5, "Normal", ["N51", "N53"], []),
    ("ENC.F5.N2", 5, "Normal", ["N52", "N51"], ["N53", "N51"]),
    ("ENC.F5.N3", 5, "Normal", ["N53", "N52"], ["N51", "N53"]),
    ("ENC.F5.E1", 5, "Elite", ["L5", "N51"], ["N53"]),
    ("ENC.F5.B1", 5, "Boss", ["B5", "N51", "N52"], []),
]


def _display_name(eid: str, floor: int, kind: str) -> str:
    if kind == "Normal":
        return f"{floor}층 일반 {eid[-1]}"
    return f"{floor}층 {'정예' if kind == 'Elite' else '보스'}"


def _full(ids: list[str]) -> list[str]:
    return [f"RD16-{x}" for x in ids]


def approved_encounter_tables() -> dict[str, list[dict]]:
    return {"EncounterDef": [
        {"id": eid, "displayName": _display_name(eid, floor, kind), "kind": kind, "floor": floor,
         "enemyIds": _full(active), "queueEnemyIds": _full(queue)}
        for eid, floor, kind, active, queue in _OFFICIAL
    ]}


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def with_owner_domains(encounters: dict[str, list[dict]]) -> dict[str, dict[str, list[dict]]]:
    return {DOM: encounters, "enemies.xlsx": read_rows(ENEMIES), "bosses.xlsx": read_rows(BOSSES)}


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


def tagged(report: dict, tag: str) -> set[tuple[str, str]]:
    """'encounters.xlsx/EncounterDef/{id}.{field}: ... {tag} ...' 오류의 (id, field) 집합."""
    out = set()
    head = f"{DOM}/EncounterDef/"
    for e in report["errors"]:
        if not e.startswith(head) or tag not in e:
            continue
        # ENC.F1.N1.enemyIds[1] → ("ENC.F1.N1", "enemyIds[1]")
        parts = e[len(head):].split(": ", 1)[0].split(".")
        out.add((".".join(parts[:3]), ".".join(parts[3:])))
    return out


def edit_row(tables: dict, eid: str, **changes) -> None:
    row = next(r for r in tables["EncounterDef"] if r["id"] == eid)
    for key, value in changes.items():
        if value is _REMOVE:
            row.pop(key, None)
        else:
            row[key] = value


class _Remove:
    """열 삭제 표식 (deepcopy에도 같은 객체)."""

    def __deepcopy__(self, memo):
        return self


_REMOVE = _Remove()

# (이름, 인카운터 ID, 변경, 기대 구조 오류 (id, field) 집합) — C# Imp041cEncounterDataContractTests.StructuralCases와 1:1
STRUCTURAL_CASES = [
    ("P1 normal active 4 allowed", "ENC.F2.N3",
     dict(enemyIds=_full(["N23", "N22", "N21", "N21"]), queueEnemyIds=[]), set()),
    ("P2 active+queue 10 allowed", "ENC.F2.N3",
     dict(enemyIds=_full(["N23", "N22"]), queueEnemyIds=_full(["N21"] * 8)), set()),
    ("P3 boss body + 4 minions allowed", "ENC.F1.B1",
     dict(enemyIds=_full(["B1", "N13", "N11", "N11", "N13"])), set()),
    ("P4 fieldConcurrentLimit ignores queue", "ENC.F3.N2",
     dict(queueEnemyIds=_full(["N33", "N33"])), set()),
    ("P5 N33 active 1 + queue 1 allowed", "ENC.F3.N3",
     dict(queueEnemyIds=_full(["N33", "N31"])), set()),
    ("N1 normal active 5", "ENC.F2.N3",
     dict(enemyIds=_full(["N23", "N22", "N21", "N21", "N22"]), queueEnemyIds=[]), {("ENC.F2.N3", "enemyIds")}),
    ("N2 active+queue 11", "ENC.F2.N3",
     dict(enemyIds=_full(["N23", "N22"]), queueEnemyIds=_full(["N21"] * 9)), {("ENC.F2.N3", "queueEnemyIds")}),
    ("N3 boss 5 minions", "ENC.F1.B1",
     dict(enemyIds=_full(["B1", "N13", "N11", "N11", "N13", "N11"])), {("ENC.F1.B1", "enemyIds")}),
    ("N4 boss 2 bodies", "ENC.F1.B1",
     dict(enemyIds=_full(["B1", "B2"])), {("ENC.F1.B1", "enemyIds[1]")}),
    ("N5 boss not first", "ENC.F1.B1",
     dict(enemyIds=_full(["N13", "B1"])), {("ENC.F1.B1", "enemyIds[0]"), ("ENC.F1.B1", "enemyIds[1]")}),
    ("N6 boss fight queue", "ENC.F1.B1",
     dict(queueEnemyIds=_full(["N13"])), {("ENC.F1.B1", "queueEnemyIds")}),
    ("N7 boss in normal active", "ENC.F1.N1",
     dict(enemyIds=_full(["N11", "B1"])), {("ENC.F1.N1", "enemyIds[1]")}),
    ("N8 boss in normal queue", "ENC.F2.N3",
     dict(queueEnemyIds=_full(["N21", "B2"])), {("ENC.F2.N3", "queueEnemyIds[1]")}),
    ("N9 elite in normal", "ENC.F1.N1",
     dict(enemyIds=_full(["N11", "L1"])), {("ENC.F1.N1", "enemyIds[1]")}),
    ("N10 elite encounter without elite", "ENC.F1.E1",
     dict(enemyIds=_full(["N13", "N11"])), {("ENC.F1.E1", "enemyIds")}),
    ("N11 boss encounter without boss body", "ENC.F1.B1",
     dict(enemyIds=_full(["N13"])), {("ENC.F1.B1", "enemyIds[0]")}),
    ("L1 combatSpawnLimit N12 active 2", "ENC.F1.N2",
     dict(enemyIds=_full(["N12", "N12"])), {("ENC.F1.N2", "enemyIds[1]")}),
    ("L2 combatSpawnLimit N23 active+queue", "ENC.F2.N3",
     dict(queueEnemyIds=_full(["N21", "N23"])), {("ENC.F2.N3", "queueEnemyIds[1]")}),
    ("L3 combatSpawnLimit N43 active+queue", "ENC.F4.N2",
     dict(queueEnemyIds=_full(["N41", "N43"])), {("ENC.F4.N2", "queueEnemyIds[1]")}),
    ("L4 combatSpawnLimit N52 active 2", "ENC.F5.N2",
     dict(enemyIds=_full(["N52", "N52"])), {("ENC.F5.N2", "enemyIds[1]")}),
    ("L5 fieldConcurrentLimit N33 active 2", "ENC.F3.N1",
     dict(enemyIds=_full(["N31", "N33", "N33"])), {("ENC.F3.N1", "enemyIds[2]")}),
]

# (이름, 인카운터 ID, 변경, 기대 정확값 오류 (id, field) 집합) — C# ExactCases와 1:1
EXACT_CASES = [
    ("E1 active order swapped", "ENC.F2.N3", dict(enemyIds=_full(["N22", "N23"])), {("ENC.F2.N3", "enemyIds")}),
    ("E2 duplicate element removed", "ENC.F1.N3", dict(enemyIds=_full(["N11"])), {("ENC.F1.N3", "enemyIds")}),
    ("E3 queue order swapped", "ENC.F3.N2", dict(queueEnemyIds=_full(["N31", "N33"])), {("ENC.F3.N2", "queueEnemyIds")}),
    ("E4 displayName changed", "ENC.F1.N1", dict(displayName="1층 일반1"), {("ENC.F1.N1", "displayName")}),
    ("E5 floor changed", "ENC.F1.N1", dict(floor=2), {("ENC.F1.N1", "floor")}),
    ("E6 kind changed", "ENC.F1.N2", dict(kind="Elite"), {("ENC.F1.N2", "kind")}),
    ("E7 official queue omitted", "ENC.F2.N3", dict(queueEnemyIds=_REMOVE), {("ENC.F2.N3", "queueEnemyIds")}),
    ("E8 extra column", "ENC.F1.N1", dict(note="x"), {("ENC.F1.N1", "note")}),
    ("E9 synthetic composition", "ENC.F1.N1", dict(enemyIds=_full(["N12"])), {("ENC.F1.N1", "enemyIds")}),
    ("E10 empty official queue omitted is equal", "ENC.F1.N1", dict(queueEnemyIds=_REMOVE), set()),
]


class EncounterWorkbookContractTests(unittest.TestCase):
    def test_g01_25_rows_match_rd16_and_appendix_exactly(self):
        self.assertTrue(ENCOUNTERS.exists(), "encounters.xlsx 파일이 없습니다.")
        wb = read_rows(ENCOUNTERS)
        self.assertEqual(set(wb), {"EncounterDef"})
        rows = wb["EncounterDef"]
        self.assertEqual(len(rows), 25)
        expected = approved_encounter_tables()["EncounterDef"]
        self.assertEqual([r["id"] for r in rows], [r["id"] for r in expected], "행 순서 (층·N1~N3·E1·B1)")
        self.assertEqual(by_id(rows), by_id(expected))
        for row in rows:
            self.assertEqual(set(row), {"id", "displayName", "kind", "floor", "enemyIds", "queueEnemyIds"}, row["id"])

    def test_g02_floor_and_kind_counts(self):
        rows = read_rows(ENCOUNTERS)["EncounterDef"]
        self.assertEqual(sorted({r["floor"] for r in rows}), [1, 2, 3, 4, 5])
        for floor in range(1, 6):
            self.assertEqual(sum(r["floor"] == floor for r in rows), 5, floor)
        self.assertEqual([sum(r["kind"] == k for r in rows) for k in ("Normal", "Elite", "Boss")], [15, 5, 5])
        active = sum(len(r["enemyIds"]) for r in rows if r["kind"] != "Boss") + sum(len(r["enemyIds"]) - 1 for r in rows if r["kind"] == "Boss")
        queue = sum(len(r["queueEnemyIds"]) for r in rows)
        bosses = sum(1 for r in rows if r["kind"] == "Boss")
        self.assertEqual((active, queue, bosses), (45, 19, 5))  # IMP-109 (UD-01 A, D-112): F3~F5 보스 시작 하수인 +3
        unique = {x for r in rows for x in r["enemyIds"] + r["queueEnemyIds"]}
        self.assertEqual(len(unique), 25)

    def test_g13_order_and_duplicates_preserved_through_exporter(self):
        rows = by_id(read_rows(ENCOUNTERS)["EncounterDef"])
        self.assertEqual(rows["ENC.F1.N3"]["enemyIds"], ["RD16-N11", "RD16-N11"])
        self.assertEqual(rows["ENC.F3.N3"]["queueEnemyIds"], ["RD16-N31", "RD16-N31"])
        self.assertEqual(rows["ENC.F2.N3"]["enemyIds"], ["RD16-N23", "RD16-N22"])
        self.assertEqual(rows["ENC.F2.N3"]["queueEnemyIds"], ["RD16-N21", "RD16-N21"])
        self.assertEqual(rows["ENC.F5.B1"]["enemyIds"], ["RD16-B5", "RD16-N51", "RD16-N52"])
        self.assertEqual(rows["ENC.F5.B1"]["queueEnemyIds"], [])

    def test_g21_staging_alone_66_pending_25_unique_0_resolved(self):
        alone = staging.validate_workbooks([ENCOUNTERS])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["table_counts"], {"EncounterDef": 25})
        self.assertEqual(alone["resolved_internal_references"], 0)
        pend = alone["pending_external_references"]
        self.assertEqual(len(pend), 69)  # IMP-109: 활성 45 + 대기 19 + 보스 본체 5
        self.assertEqual(len({p["target_id"] for p in pend}), 25)
        by_field = {"enemyIds": 0, "queueEnemyIds": 0}
        for p in pend:
            by_field[p["field"].split("[")[0]] += 1
        self.assertEqual(by_field, {"enemyIds": 50, "queueEnemyIds": 19})  # 활성 45 + 보스 본체 5 = 50
        owners = {p["owner_domain"] for p in pend if p["target_id"].startswith("RD16-B")}
        self.assertEqual(owners, {"bosses.xlsx"})
        self.assertEqual(sum(p["target_id"].startswith("RD16-B") for p in pend), 5)

    def test_g23_full_16_files_591_rows_949_resolved_0_pending(self):
        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 591 + 53 + 20 + 8)  # IMP-109: +8 -> 672
        c = full["table_counts"]
        self.assertEqual(
            (c["EncounterDef"], c["EnemyDef"], c["BossPatternDef"], c["EffectDef"], c["CardDef"], c["AllyMonsterDef"], c["PoolDef"]),
            (25, 25, 5, 209, 192, 100, 16),
        )
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 949 + 49 + 6 + 30 + 11)  # IMP-109: +11 -> 1045


class EncounterRuleTests(unittest.TestCase):
    def test_baseline_with_owner_domains_passes(self):
        rep = validate_tables(with_owner_domains(approved_encounter_tables()))
        self.assertTrue(rep["ok"], rep["errors"])

    def test_structural_cases_match_csharp(self):
        for name, eid, changes, expected in STRUCTURAL_CASES:
            with self.subTest(name):
                t = approved_encounter_tables()
                edit_row(t, eid, **copy.deepcopy(changes))
                rep = validate_tables(with_owner_domains(t))
                self.assertEqual(tagged(rep, STRUCT_TAG), expected, rep["errors"])

    def test_exact_cases_match_csharp(self):
        for name, eid, changes, expected in EXACT_CASES:
            with self.subTest(name):
                t = approved_encounter_tables()
                edit_row(t, eid, **copy.deepcopy(changes))
                rep = validate_tables({DOM: t})
                self.assertEqual(tagged(rep, EXACT_TAG), expected, rep["errors"])
                self.assertEqual(rep["ok"], not expected, rep["errors"])

    def test_presence_duplicate_and_unregistered(self):
        t = approved_encounter_tables()
        t["EncounterDef"] = [r for r in t["EncounterDef"] if r["id"] != "ENC.F3.E1"]
        rep = validate_tables({DOM: t})
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F3.E1.id", "ENC.F3.E1"), rep["errors"])

        t = approved_encounter_tables()
        t["EncounterDef"].append(copy.deepcopy(t["EncounterDef"][0]))
        rep = validate_tables({DOM: t})
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F1.N1", "중복"), rep["errors"])

        t = approved_encounter_tables()
        extra = copy.deepcopy(t["EncounterDef"][0])
        extra.update(id="ENC.F6.N1", displayName="6층 일반 1")
        t["EncounterDef"].append(extra)
        rep = validate_tables({DOM: t})
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F6.N1.id", "등록되지 않은"), rep["errors"])

        # 합성 교체(수량 유지): 공식 ID를 다른 ID로 바꾸면 미등록 거부 + 공식 행 누락
        t = approved_encounter_tables()
        t["EncounterDef"][0]["id"] = "ENC.X.N1"
        rep = validate_tables({DOM: t})
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.X.N1.id", "등록되지 않은"), rep["errors"])
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F1.N1.id"), rep["errors"])

        # encounters.xlsx 미적재 staging은 25종 존재를 강제하지 않는다
        rep = staging.validate_workbooks([ENEMIES, BOSSES])
        self.assertTrue(rep["ok"], rep["errors"])

    def test_failed_array_read_skips_reference_checks(self):
        # C# EncounterDataSchema와 동일: 읽기에 실패한 배열은 참조 검사를 하지 않는다 (원소 위치 어긋남 방지)
        t = approved_encounter_tables()
        edit_row(t, "ENC.F2.N3", queueEnemyIds=[5, "RD16-N99"])
        rep = validate_tables({DOM: t})
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F2.N3.queueEnemyIds[0]"), rep["errors"])
        self.assertFalse(any("RD16-N99" in e for e in rep["errors"]), rep["errors"])
        self.assertFalse(any(p["target_id"] == "RD16-N99" for p in rep["pending_external_references"]))

    def test_types_and_required_fields(self):
        cases = [
            ("enemyIds element not string", dict(enemyIds=[11]), "ENC.F1.N1.enemyIds[0]"),
            ("enemyIds empty", dict(enemyIds=[]), "ENC.F1.N1.enemyIds"),
            ("enemyIds missing", dict(enemyIds=_REMOVE), "ENC.F1.N1.enemyIds"),
            ("queue element not string", dict(queueEnemyIds=[True]), "ENC.F1.N1.queueEnemyIds[0]"),
            ("queue element empty", dict(queueEnemyIds=[" "]), "ENC.F1.N1.queueEnemyIds[0]"),
            ("floor string", dict(floor="1"), "ENC.F1.N1.floor"),
            ("floor bool", dict(floor=True), "ENC.F1.N1.floor"),
            ("floor float", dict(floor=1.5), "ENC.F1.N1.floor"),
            ("floor 0", dict(floor=0), "ENC.F1.N1.floor"),
            ("floor missing", dict(floor=_REMOVE), "ENC.F1.N1.floor"),
            ("reference kind mismatch", dict(enemyIds=["CUR_001"]), "ENC.F1.N1.enemyIds[0]"),
            ("unregistered enemy", dict(enemyIds=["RD16-N99"]), "ENC.F1.N1.enemyIds[0]"),
        ]
        for name, changes, prefix in cases:
            with self.subTest(name):
                t = approved_encounter_tables()
                edit_row(t, "ENC.F1.N1", **changes)
                rep = validate_tables({DOM: t})
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/{prefix}"), f"{name}: {rep['errors']}")
                self.assertFalse(any(p["target_id"] == "RD16-N99" for p in rep["pending_external_references"]))

        # 배열이 아닌 셀(비 JSON 문자열)은 exporter 전달 경계에서 거부된다
        for field, raw in (("enemyIds", "RD16-N11"), ("queueEnemyIds", "x"), ("enemyIds", '{"a":1}')):
            with self.subTest(field + " not array"), tempfile.TemporaryDirectory() as tmp:
                p = pathlib.Path(tmp) / DOM
                wb = openpyxl.Workbook()
                ws = wb.active
                ws.title = "EncounterDef"
                ws.append(["id", "displayName", "kind", "floor", "enemyIds", "queueEnemyIds"])
                row = ["ENC.F1.N1", "1층 일반 1", "Normal", 1, '["RD16-N11"]', "[]"]
                row[4 if field == "enemyIds" else 5] = raw
                ws.append(row)
                wb.save(p)
                wb.close()
                rep = staging.validate_workbooks([p])
                self.assertFalse(rep["ok"])
                self.assertTrue(any(field in e for e in rep["errors"]), rep["errors"])

    def test_g22_loaded_owner_domain_missing_target_is_invalid_not_pending(self):
        enemies = read_rows(ENEMIES)
        enemies["EnemyDef"] = [r for r in enemies["EnemyDef"] if r["id"] != "RD16-N13"]
        rep = validate_tables({DOM: approved_encounter_tables(), "enemies.xlsx": enemies})
        self.assertFalse(rep["ok"])
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F1.E1.enemyIds[1]", "RD16-N13"), rep["errors"])
        self.assertTrue(has_error(rep, f"{DOM}/EncounterDef/ENC.F1.B1.enemyIds[1]", "RD16-N13"), rep["errors"])
        self.assertFalse(any(p["target_id"] == "RD16-N13" for p in rep["pending_external_references"]))
        # 보스 도메인 미적재 → 보스 본체 5건은 PendingExternal 유지
        self.assertEqual(sorted(p["target_id"] for p in rep["pending_external_references"] if p["expected_kind"] == "Enemy"),
                         [f"RD16-B{f}" for f in range(1, 6)])

    def test_g24_fix10a_placement_cross_check_runs_independently(self):
        # B5(전체 광역 보유)를 2층 보스 인카운터에 배치: 교차 검증이 BossPatternDef/BP.BOSS.B5에 별도 오류를 낸다
        t = approved_encounter_tables()
        edit_row(t, "ENC.F2.B1", enemyIds=_full(["B5", "N21"]))
        rep = validate_tables(with_owner_domains(t))
        self.assertTrue(has_error(rep, "bosses.xlsx/BossPatternDef/BP.BOSS.B5.rangeType", "FIX-10A"), rep["errors"])

        # 실제 배치 층을 바꾸면 선언 floor 불일치도 교차 검증이 낸다
        t = approved_encounter_tables()
        edit_row(t, "ENC.F5.B1", floor=2)
        rep = validate_tables(with_owner_domains(t))
        self.assertTrue(has_error(rep, "bosses.xlsx/BossPatternDef/BP.BOSS.B5.rangeType", "FIX-10A"), rep["errors"])
        self.assertTrue(has_error(rep, "bosses.xlsx/BossPatternDef/BP.BOSS.B5.floor", "FIX-10A"), rep["errors"])

        # 배치 행이 없으면 추정하지 않고 오류
        t = approved_encounter_tables()
        t["EncounterDef"] = [r for r in t["EncounterDef"] if r["id"] != "ENC.F5.B1"]
        rep = validate_tables(with_owner_domains(t))
        self.assertTrue(has_error(rep, "bosses.xlsx/BossPatternDef/BP.BOSS.B5.floor", "확인할 수 없습니다"), rep["errors"])

        # encounters.xlsx 미적재 부분 staging은 기존 계약대로 교차 검증을 하지 않는다
        rep = staging.validate_workbooks([BOSSES])
        self.assertTrue(rep["ok"], rep["errors"])
        self.assertFalse(any("FIX-10A" in e for e in rep["errors"]))

    def test_g25_exporter_preserves_array_order_duplicates_and_empty_queue(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = write_tables(pathlib.Path(tmp) / DOM, approved_encounter_tables())
            book = openpyxl.load_workbook(path, read_only=True)
            try:
                rows, _ = exporter.catalog_rows(book["EncounterDef"], f"{DOM}/EncounterDef")
            finally:
                book.close()
        rows = by_id(rows)
        self.assertEqual(rows["ENC.F1.N3"]["enemyIds"], ["RD16-N11", "RD16-N11"])
        self.assertEqual(rows["ENC.F4.N3"]["queueEnemyIds"], ["RD16-N42", "RD16-N41"])
        self.assertEqual(rows["ENC.F1.N1"]["queueEnemyIds"], [])


if __name__ == "__main__":
    unittest.main()
