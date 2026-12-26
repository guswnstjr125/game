#!/usr/bin/env python3
"""IMP-043B (#206) 공식 이벤트 EventDef 8종·칸 템플릿 MapSlotTemplate 45칸 staging 계약 및 RD-18 §6.16 테스트.

기대값은 RD-12 §7.2·RD-21 §18(이벤트), RD-11 §2.1(칸), RD-18 §9·부록 §7과 EXEC-01 승인 계약(D-01~05, 14·22 가중치)에서 가져온다.
거부 사례 표는 C# Imp043bRunEventDataContractTests.cs의 Cases와 1:1 동치다 (C# 전체 카탈로그·C# staging·Python staging 같은 판정).
정적 데이터·스키마·Excel → JSON → Core 전달만 검증한다. 제품 이벤트 실행기·맵 생성의 공식 데이터 연결은 IMP-044다 (D-04).
"""
from __future__ import annotations

import copy
import json
import pathlib
import subprocess
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402
from test_export_game_data import ENV, write_official_fixture  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
RUN_EVENTS = STAGING / "run-events.xlsx"
EXPORTER = ROOT / "tools" / "export_game_data.py"

EVENT_ORDER = [
    "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
    "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER",
]
EXPECTED_EVENTS = {
    "EVT_DEVIL_PACT": ("악마 계약", "Standard", [1, 2, 3, 4, 5], 14),
    "EVT_BLOOD_ALTAR": ("피의 제단", "BloodAltar", [1, 2, 3, 4, 5], 14),
    "EVT_CURSED_CHEST": ("저주 상자", "Standard", [1, 2, 3, 4, 5], 14),
    "EVT_SOUL_PRISON": ("영혼 감옥", "SpecialCombat", [1, 2, 3, 4, 5], 14),
    "EVT_WANDER_MERCHANT": ("방랑 상인", "Standard", [1, 4, 5], 22),
    "EVT_FORGOTTEN_SHRINE": ("잊힌 제단", "Standard", [1, 2], 22),
    "EVT_DARK_WAGER": ("어둠의 내기", "Standard", [2, 3, 5], 22),
    "EVT_GRAVE_WHISPER": ("묘지의 속삭임", "Standard", [3, 4], 22),
}
RANDOM_SLOTS = {"NODE.F1.P3", "NODE.F1.P4", "NODE.F1.P6"} | {f"NODE.F{f}.P{p}" for f in range(2, 6) for p in (3, 4)}


def _row(rows, rid):
    return next(r for r in rows if r["id"] == rid)


def _clone_with_id(rows, src, new_id):
    r = copy.deepcopy(_row(rows, src))
    r["id"] = new_id
    rows.append(r)


def _e2(e, s):
    _row(e, "EVT_BLOOD_ALTAR")["choices"][0]["costs"][0]["value"] = 9


def _e3(e, s):
    _row(e, "EVT_SOUL_PRISON")["choices"][0]["effects"][0]["outcomes"][0]["weight"] = 60


def _e11(e, s):
    _row(e, "EVT_WANDER_MERCHANT")["choices"][0]["effects"][0]["skippable"] = "true"


def _set(rows_index, rid, key, value):
    def mutate(e, s):
        _row((e, s)[rows_index], rid)[key] = value
    return mutate


def _choice_effects(rid, option, effects):
    def mutate(e, s):
        _row(e, rid)["choices"][option]["effects"] = effects
    return mutate


# C# Imp043bRunEventDataContractTests.Cases와 같은 표 (이름·변경·기대 (id, field)).
CASES = [
    ("E1 weight changed", _set(0, "EVT_DEVIL_PACT", "weight", 15),
     {("EVT_DEVIL_PACT", "weight"), ("F1", "weight"), ("F2", "weight"), ("F3", "weight"), ("F4", "weight"), ("F5", "weight")}),
    ("E2 altar cost 9", _e2, {("EVT_BLOOD_ALTAR", "choices"), ("EVT_BLOOD_ALTAR", "option1HpCost")}),
    ("E3 branch sum 110", _e3, {("EVT_SOUL_PRISON", "choices"), ("EVT_SOUL_PRISON", "choices[0].effects[0].outcomes")}),
    ("E4 unknown op", _choice_effects("EVT_GRAVE_WHISPER", 1, [{"op": "UpgradeCard"}]),
     {("EVT_GRAVE_WHISPER", "choices"), ("EVT_GRAVE_WHISPER", "choices[1].effects[0].op")}),
    ("E5 shrine floor 3", _set(0, "EVT_FORGOTTEN_SHRINE", "eligibleFloors", [1, 2, 3]),
     {("EVT_FORGOTTEN_SHRINE", "eligibleFloors"), ("F3", "weight")}),
    ("E6 sanctuary", lambda e, s: _clone_with_id(e, "EVT_CURSED_CHEST", "EVT_SANCTUARY"), {("EVT_SANCTUARY", "id")}),
    ("E12 non-EVT extra row", lambda e, s: e.append({"id": "LEGACY_FOUNTAIN", "displayName": "x", "kind": "Standard"}), {("LEGACY_FOUNTAIN", "id")}),
    ("E7 missing event", lambda e, s: e.remove(_row(e, "EVT_GRAVE_WHISPER")), {("EVT_GRAVE_WHISPER", "id")}),
    ("E8 leave has effect", _choice_effects("EVT_DEVIL_PACT", 2, [{"op": "GainGold", "value": 5}]),
     {("EVT_DEVIL_PACT", "choices"), ("EVT_DEVIL_PACT", "choices[2]")}),
    ("E9 extra column", _set(0, "EVT_CURSED_CHEST", "poolId", "POOL.RELIC.NORMAL"), {("EVT_CURSED_CHEST", "poolId")}),
    ("E10 weight string", _set(0, "EVT_DARK_WAGER", "weight", "22"), {("EVT_DARK_WAGER", "weight")}),
    ("E11 skippable string", _e11, {("EVT_WANDER_MERCHANT", "choices"), ("EVT_WANDER_MERCHANT", "choices[0].effects[0].skippable")}),
    ("M1 floor one shop", _set(1, "NODE.F1.P6", "kind", "Shop"), {("NODE.F1.P6", "kind")}),
    ("M2 RestOrEvent at elite", _set(1, "NODE.F2.P5", "kind", "RestOrEvent"), {("NODE.F2.P5", "kind")}),
    ("M3 duplicate slot", lambda e, s: s.append(copy.deepcopy(_row(s, "NODE.F1.P1"))), {("NODE.F1.P1", "id")}),
    ("M4 missing slot", lambda e, s: s.remove(_row(s, "NODE.F3.P4")), {("NODE.F3.P4", "id")}),
    ("M5 encounter on rest", _set(1, "NODE.F1.P8", "encounterId", "ENC.F1.N1"), {("NODE.F1.P8", "encounterId")}),
    ("M6 wrong encounter", _set(1, "NODE.F2.P7", "encounterId", "ENC.F2.N2"), {("NODE.F2.P7", "encounterId")}),
    ("M7 unknown kind", _set(1, "NODE.F1.P3", "kind", "Treasure"), {("NODE.F1.P3", "kind")}),
    ("M8 unregistered slot", lambda e, s: _clone_with_id(s, "NODE.F5.P8", "NODE.F6.P1"), {("NODE.F6.P1", "id")}),
]


def error_locations(errors: list[str]) -> set[tuple[str, str]]:
    """'run-events.xlsx/EventDef/EVT_X.field: ...' → (id, field). id에 점이 있는 NODE.F1.P1·층 키 F1도 처리한다."""
    out = set()
    for message in errors:
        head = message.split(": ", 1)[0]
        parts = head.split("/", 2)
        if len(parts) < 3 or parts[1] not in ("EventDef", "MapSlotTemplate"):
            continue
        rest = parts[2]
        if rest.startswith("NODE."):
            pieces = rest.split(".")
            rid, field = ".".join(pieces[:3]), ".".join(pieces[3:])
        else:
            rid, _, field = rest.partition(".")
        out.add((rid, field or "id"))  # 행 단위 오류(중복 ID 등)는 필드 없이 보고된다 → id
    return out


class RunEventWorkbookContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.book = read_rows(RUN_EVENTS)

    def test_a_event_rows_match_approved_table_and_python_canon(self):
        events = self.book["EventDef"]
        self.assertEqual([r["id"] for r in events], EVENT_ORDER)
        self.assertEqual(set(staging.OFFICIAL_EVENTS), set(EVENT_ORDER))
        for r in events:
            name, kind, floors, weight = EXPECTED_EVENTS[r["id"]]
            self.assertEqual((r["displayName"], r["kind"], r["eligibleFloors"], r["weight"]), (name, kind, floors, weight), r["id"])
            self.assertTrue(staging.run_event_json_equals(r["choices"], staging.OFFICIAL_EVENTS[r["id"]]["choices"]), r["id"])
            self.assertEqual(r["choices"][2], {"option": 3, "conditions": [], "costs": [], "effects": []}, r["id"])
        for f in range(1, 6):
            on_floor = [r for r in events if f in r["eligibleFloors"]]
            self.assertEqual((len(on_floor), sum(r["weight"] for r in on_floor)), (6, 100), f)
        altar = _row(events, "EVT_BLOOD_ALTAR")
        self.assertEqual((altar["option1HpCost"], altar["nodeBuffPoolId"]), (8, "POOL.NODE_BUFF"))
        self.assertEqual(altar["choices"][0]["costs"], [{"op": "CurrentHpLoss", "value": 8}])
        self.assertFalse(any("SANCTUARY" in r["id"] for r in events))
        encoded = json.dumps([r["choices"] for r in events])
        self.assertNotIn("POOL.TOP", encoded)
        self.assertNotIn("EFF.EVT", encoded)
        self.assertEqual(encoded.count("ENC.F{floor}.N3"), 2)

    def test_b_map_slot_rows_45_with_11_rest_or_event(self):
        slots = self.book["MapSlotTemplate"]
        self.assertEqual([r["id"] for r in slots], list(staging.OFFICIAL_SLOTS))
        self.assertEqual({r["id"] for r in slots if r["kind"] == "RestOrEvent"}, RANDOM_SLOTS)
        self.assertEqual(sum(1 for r in slots if r["kind"] != "RestOrEvent"), 34)
        self.assertEqual([r["floor"] for r in slots if r["kind"] == "Shop"], [2, 3, 4, 5])
        for r in slots:
            f, p = r["floor"], r["position"]
            self.assertEqual(r["displayName"], f"{f}층 {p}번 칸 템플릿")
            self.assertEqual(r.get("encounterId"), staging.official_slot_encounter(f, p), r["id"])
        self.assertEqual(len({r["encounterId"] for r in slots if "encounterId" in r}), 25)
        self.assertEqual(set(self.book), {"EventDef", "MapSlotTemplate"}, "신규 EffectDef·PoolDef 0행 (D-05)")

    def test_map_template_layouts_3x2pow4_is_48(self):
        """RunMapLayout.EnumerateAllowed와 같은 셈: 층마다 RestOrEvent 칸 하나를 중간 휴식으로 고른다."""
        slots = self.book["MapSlotTemplate"]
        per_floor = [sum(1 for r in slots if r["floor"] == f and r["kind"] == "RestOrEvent") for f in range(1, 6)]
        self.assertEqual(per_floor, [3, 2, 2, 2, 2])
        total = 1
        for n in per_floor:
            total *= n
        self.assertEqual(total, 48)
        fixed = {k: sum(1 for r in slots if r["kind"] == k) for k in ("Battle", "Elite", "Boss", "Shop", "Rest")}
        self.assertEqual(fixed, {"Battle": 15, "Elite": 5, "Boss": 5, "Shop": 4, "Rest": 5})
        # 생성 결과: 휴식 5 + 층당 중간 휴식 1 = 10, 이벤트 11 - 5 = 6
        self.assertEqual((fixed["Rest"] + 5, sum(per_floor) - 5), (10, 6))


class RunEventStagingTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.base = read_rows(RUN_EVENTS)

    def validate(self, events, slots):
        path = write_tables(self.root / "run-events.xlsx", {"EventDef": events, "MapSlotTemplate": slots})
        return staging.validate_workbooks([path])

    def test_alone_49_pending_and_full_17_files_644_rows_998_resolved(self):
        alone = staging.validate_workbooks([RUN_EVENTS])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["resolved_internal_references"], 0)
        kinds = [p["expected_kind"] for p in alone["pending_external_references"]]
        self.assertEqual((len(kinds), kinds.count("Encounter"), kinds.count("Pool"), kinds.count("Card")), (49, 35, 9, 5))
        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 664)
        self.assertEqual(full["table_counts"], {
            "AllyMonsterDef": 100, "BossPatternDef": 5, "CardDef": 192, "ClassDef": 4, "EffectDef": 205, "EncounterDef": 25,
            "EnemyDef": 25, "EventDef": 8, "EvolutionPathDef": 8, "FloorEffectDef": 1, "FusionRecipeDef": 7,
            "MapSlotTemplate": 45, "NodeBuffDef": 3, "PoolDef": 16, "RelicDef": 12, "StatusDef": 8,
        })
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 949 + 49 + 6 + 30)  # FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6

    def test_rejection_cases_same_table_as_csharp(self):
        baseline = self.validate(copy.deepcopy(self.base["EventDef"]), copy.deepcopy(self.base["MapSlotTemplate"]))
        self.assertTrue(baseline["ok"], baseline["errors"])
        for name, mutate, expected in CASES:
            with self.subTest(name):
                events = copy.deepcopy(self.base["EventDef"])
                slots = copy.deepcopy(self.base["MapSlotTemplate"])
                mutate(events, slots)
                report = self.validate(events, slots)
                self.assertFalse(report["ok"], name)
                found = error_locations(report["errors"])
                self.assertTrue(expected <= found, f"{name}: {sorted(expected - found)}\n{report['errors']}")

    def test_ownership_other_domain_rejected(self):
        path = write_tables(self.root / "encounters.xlsx", {"EventDef": copy.deepcopy(self.base["EventDef"])})
        report = staging.validate_workbooks([path])
        self.assertFalse(report["ok"])

    def test_legacy_rows_not_checked_for_exact_values_when_check_official_false(self):
        legacy_slot = {"id": "NODE.F1.P6", "displayName": "1층 6칸", "kind": "Shop", "floor": 1, "position": 6}
        self.assertEqual(staging.map_slot_row_errors("NODE.F1.P6", legacy_slot, check_official=False), [])
        self.assertTrue(staging.map_slot_row_errors("NODE.F1.P6", legacy_slot, check_official=True))
        bad = dict(legacy_slot, id="NODE.F2.P6", floor=2, kind="RestOrEvent")
        self.assertTrue(staging.map_slot_row_errors("NODE.F2.P6", bad, check_official=False), "구조 규칙은 문맥과 무관")


class RunEventPipelineTests(unittest.TestCase):
    """실제 run-events.xlsx 행 → 공식 fixture 워크북 → export_game_data --catalog(C# CatalogCheck Official 검증) → JSON 보존 확인."""

    def test_excel_to_json_to_core_preserves_event_and_slot_rows(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            workbook, output = root / "OfficialCatalog.xlsx", root / "OfficialCatalog"
            write_official_fixture(workbook)
            result = subprocess.run(
                [sys.executable, str(EXPORTER), "--catalog", "--input", str(workbook), "--out", str(output)],
                capture_output=True, text=True, encoding="utf-8", timeout=300, env=ENV,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            events = json.loads((output / "EventDef.json").read_text(encoding="utf-8"))["rows"]
            slots = json.loads((output / "MapSlotTemplate.json").read_text(encoding="utf-8"))["rows"]
        source = read_rows(RUN_EVENTS)
        self.assertEqual(by_id(events), by_id(source["EventDef"]))
        self.assertEqual(by_id(slots), by_id(source["MapSlotTemplate"]))
        self.assertIsInstance(by_id(events)["EVT_SOUL_PRISON"]["choices"][0], dict)

    def test_official_context_rejects_synthetic_legacy_event_and_slot_rows(self):
        """공식 fixture에 레거시 합성 행(1층 P6 Shop)을 다시 넣으면 C# CatalogCheck(Official)가 거부한다 (검증 우회 없음)."""
        def legacy_slot(book):
            sheet = book["MapSlotTemplate"]
            header = [c.value for c in sheet[1]]
            for row in sheet.iter_rows(min_row=2):
                if row[header.index("id")].value == "NODE.F1.P6":
                    row[header.index("kind")].value = "Shop"
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            workbook = root / "OfficialCatalog.xlsx"
            write_official_fixture(workbook, legacy_slot)
            result = subprocess.run(
                [sys.executable, str(EXPORTER), "--catalog", "--input", str(workbook), "--out", str(root / "out")],
                capture_output=True, text=True, encoding="utf-8", timeout=300, env=ENV,
            )
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("NODE.F1.P6", result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()
