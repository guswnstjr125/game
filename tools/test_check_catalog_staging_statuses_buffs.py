#!/usr/bin/env python3
"""IMP-042 (#204) 상태이상·노드 버프 staging 계약 테스트 (`statuses-buffs.xlsx`).

기대값 근거:
- 상태 8종·성전 압박·POOL.NODE_BUFF: RD-18 부록 §7, RD-18 §6, RD-10 §3 S02 (Burn·Poison 20, Shield 99)
- 노드 버프 3종: RD-18 부록 §8, RD-18 §7 (수치 1·1·4, 풀 하나, 기간 확률은 행에 복사하지 않음)
- 성전 압박: RD-16 §11 (4층 정예 RD16-L4가 부여), RD-18 §6 (HandlerId)
- 소유 테이블: RD-18 §16.1
상태 수명·기간 추첨·전투 시작 순서는 Core 계약(IMP-026A·026B)이며 C# Imp042 테스트가 대조한다.
"""
from __future__ import annotations

import copy
import pathlib
import re
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
BUFFS = STAGING / "statuses-buffs.xlsx"
CLASSES = STAGING / "classes.xlsx"
NEC = STAGING / "cards-nec.xlsx"
# IMP-040A (RD-18 §6.3): cards-nec.xlsx의 몬스터 카드 희생 후속 효과(EFF.MON.NEC.*)는 monsters-nec.xlsx 소유라
# 다른 도메인 참조를 함께 검증할 때 두 파일을 같이 넣는다 (test_check_catalog_staging_nec.py와 같은 방식).
MONSTERS = STAGING / "monsters-nec.xlsx"
RELICS = STAGING / "relics.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

# RD-18 §6 전투형 상태 8종의 StatusDef.kind (DataSchemaValidator.ApprovedStatusKinds와 같은 이름)
STATUS_KINDS = {
    "STATUS_BURN": "Burn", "STATUS_POISON": "Poison", "STATUS_WEAK": "Weak",
    "STATUS_VULNERABLE": "Vulnerable", "STATUS_SHIELD": "Shield", "STATUS_BIND": "Bind",
    "STATUS_STUN": "Stun", "STATUS_CANNOT_HEAL": "CannotHeal",
}
# RD-10 S02·T02: Burn·Poison 스택 상한 20, Shield 합 99. 기간형 상태에는 스택 상한을 두지 않는다.
MAX_STACKS = {"STATUS_BURN": 20, "STATUS_POISON": 20, "STATUS_SHIELD": 99}

# RD-18 §7·부록 §8: (값, 효과 kind). 효과 ID는 RD-18 §16.1의 EFF.NB.* 접두에 정의 ID 꼬리를 붙인다.
NODE_BUFFS = {
    "NB.ALLY_ATK": (1, "AllyAtkAdd"),
    "NB.FIRST_CRYSTAL": (1, "CrystalGain"),
    "NB.PLAYER_SHIELD": (4, "Shield"),
}


def effect_id(buff_id: str) -> str:
    return "EFF.NB." + buff_id[len("NB."):]


def appendix_rows(section_prefix: str) -> dict[str, str]:
    """부록 한 절의 `정식 ID` → 이름."""
    rows: dict[str, str] = {}
    section = ""
    for line in APPENDIX.read_text(encoding="utf-8").splitlines():
        if line.startswith("## "):
            section = line
            continue
        if section.startswith(section_prefix) and line.startswith("| `"):
            cols = [c.strip() for c in line.strip().strip("|").split("|")]
            rows[cols[0].strip("`")] = cols[1]
    return rows


class StatusBuffWorkbookTests(unittest.TestCase):
    """공식 자료와 행 단위 대조 (T07)."""

    @classmethod
    def setUpClass(cls):
        cls.tables = read_rows(BUFFS)

    def test_workbook_owns_only_rd18_tables(self):
        self.assertEqual(sorted(self.tables), sorted(staging.DOMAIN_SPECS["statuses-buffs.xlsx"][1]))
        self.assertEqual({name: len(rows) for name, rows in self.tables.items()},
                         {"StatusDef": 8, "FloorEffectDef": 1, "NodeBuffDef": 3, "PoolDef": 1, "EffectDef": 3})

    def test_status_rows_match_appendix(self):
        official = {k: v for k, v in appendix_rows("## 7.").items() if k.startswith("STATUS_")}
        self.assertEqual(sorted(official), sorted(STATUS_KINDS))
        rows = by_id(self.tables["StatusDef"])
        self.assertEqual(sorted(rows), sorted(STATUS_KINDS))
        self.assertNotIn("STATUS_TAUNT", rows)
        for sid, row in rows.items():
            self.assertEqual(row["displayName"], official[sid], sid)
            self.assertEqual(row["kind"], STATUS_KINDS[sid], sid)
            self.assertEqual(row.get("maxStacks"), MAX_STACKS.get(sid), sid)
            self.assertEqual(set(row) - {"id", "displayName", "kind", "maxStacks"}, set(), sid)

    def test_crusade_pressure_row(self):
        self.assertEqual(appendix_rows("## 7.")["FD.CRUSADE_PRESSURE"], "성전 압박")
        self.assertEqual(self.tables["FloorEffectDef"], [{
            "id": "FD.CRUSADE_PRESSURE", "displayName": "성전 압박", "kind": "FloorDebuff",
            "floor": 4, "effectId": "CrusadePressure",
        }])

    def test_node_buff_rows_match_appendix(self):
        official = appendix_rows("## 8.")
        self.assertEqual(sorted(official), sorted(NODE_BUFFS))
        rows = by_id(self.tables["NodeBuffDef"])
        self.assertEqual(sorted(rows), sorted(NODE_BUFFS))
        for bid, (value, _) in NODE_BUFFS.items():
            self.assertEqual(rows[bid], {
                "id": bid, "displayName": official[bid], "kind": "NodeBuff", "value": value,
                "poolId": "POOL.NODE_BUFF", "effectId": effect_id(bid),
            })

    def test_effect_rows_match_node_buffs(self):
        rows = by_id(self.tables["EffectDef"])
        self.assertEqual(sorted(rows), sorted(effect_id(b) for b in NODE_BUFFS))
        names = appendix_rows("## 8.")
        for bid, (value, kind) in NODE_BUFFS.items():
            self.assertEqual(rows[effect_id(bid)], {
                "id": effect_id(bid), "displayName": names[bid], "kind": kind, "amount": value,
            })
        refs = [row["effectId"] for row in self.tables["NodeBuffDef"]]
        self.assertEqual(sorted(refs), sorted(rows), "효과 하나는 노드 버프 하나만 참조한다")

    def test_node_buff_pool(self):
        self.assertEqual(appendix_rows("## 7.")["POOL.NODE_BUFF"], "노드 버프 공통 풀")
        self.assertEqual(self.tables["PoolDef"], [{
            "id": "POOL.NODE_BUFF", "displayName": "노드 버프 공통 풀", "kind": "NodeBuff",
            "entries": sorted(NODE_BUFFS),
        }])

    def test_duration_table_is_not_copied_into_rows(self):
        # RD-18 §7·§11: 기간 확률(B01 70/25/5)과 런 인스턴스 정보는 정의 행에 없다.
        forbidden = {"durationProbs", "duration", "remainingNodes", "classId", "effectIds"}
        for table in ("NodeBuffDef", "EffectDef", "PoolDef"):
            for row in self.tables[table]:
                self.assertEqual(forbidden & set(row), set(), f"{table}/{row['id']}")


class StatusBuffStagingTests(unittest.TestCase):
    def test_alone_resolves_internally(self):
        report = staging.validate_workbooks([BUFFS])
        self.assertTrue(report["ok"], report["errors"])
        self.assertEqual(report["pending_external_references"], [])
        self.assertEqual(report["resolved_internal_references"], 3)  # POOL.NODE_BUFF.entries 3
        self.assertEqual(report["table_counts"],
                         {"EffectDef": 3, "FloorEffectDef": 1, "NodeBuffDef": 3, "PoolDef": 1, "StatusDef": 8})

    def test_resolves_status_references_of_other_domains(self):
        before = staging.validate_workbooks([CLASSES, NEC, MONSTERS, RELICS])
        after = staging.validate_workbooks([CLASSES, NEC, MONSTERS, RELICS, BUFFS])
        self.assertTrue(before["ok"], before["errors"])
        self.assertTrue(after["ok"], after["errors"])
        statuses = [p for p in before["pending_external_references"] if p["owner_domain"] == "statuses-buffs.xlsx"]
        by_source: dict[str, int] = {}
        for p in statuses:
            by_source[p["source_domain"]] = by_source.get(p["source_domain"], 0) + 1
        self.assertEqual(by_source, {"cards-nec.xlsx": 5, "monsters-nec.xlsx": 6, "relics.xlsx": 2})
        self.assertEqual(len(after["pending_external_references"]), len(before["pending_external_references"]) - 13)
        self.assertFalse(any(p["owner_domain"] == "statuses-buffs.xlsx" for p in after["pending_external_references"]))
        self.assertEqual(after["resolved_internal_references"], before["resolved_internal_references"] + 13 + 3)


class StatusBuffMutationTests(unittest.TestCase):
    """기존 staging 검증기가 거부하는 잘못된 데이터 (C# Imp042 테스트와 같은 표)."""

    def setUp(self):
        self.tables = read_rows(BUFFS)
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def errors_for(self, edit) -> list[str]:
        tables = copy.deepcopy(self.tables)
        edit(tables)
        report = staging.validate_workbooks([write_tables(pathlib.Path(self.tmp.name) / "statuses-buffs.xlsx", tables)])
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, fragment: str, edit):
        errors = self.errors_for(edit)
        self.assertTrue(any(fragment in e for e in errors), errors)

    def test_pool_entry_missing_in_same_domain(self):
        self.assert_rejects("POOL.NODE_BUFF.entries[2]: 동일 도메인 내부 참조 'NB.PLAYER_SHIELD'",
                            lambda t: t.update(NodeBuffDef=t["NodeBuffDef"][:2]))

    def test_pool_entry_wrong_kind(self):
        self.assert_rejects("POOL.NODE_BUFF.entries[0]: 'STATUS_BURN' 종류 불일치",
                            lambda t: t["PoolDef"][0].update(entries=["STATUS_BURN", "NB.FIRST_CRYSTAL", "NB.PLAYER_SHIELD"]))

    def test_pool_entry_unregistered(self):
        self.assert_rejects("POOL.NODE_BUFF.entries[0]",
                            lambda t: t["PoolDef"][0].update(entries=["NB.UNKNOWN", "NB.FIRST_CRYSTAL", "NB.PLAYER_SHIELD"]))

    def test_pool_duplicate_and_kind(self):
        self.assert_rejects("POOL.NODE_BUFF.entries[1]: 중복 항목",
                            lambda t: t["PoolDef"][0].update(entries=["NB.ALLY_ATK", "NB.ALLY_ATK"]))
        self.assert_rejects("POOL.NODE_BUFF.kind", lambda t: t["PoolDef"][0].update(kind="Buff"))

    def test_forbidden_and_legacy_ids(self):
        self.assert_rejects("StatusDef/STATUS_TAUNT: 레거시 또는 금지 ID",
                            lambda t: t["StatusDef"].append({"id": "STATUS_TAUNT", "displayName": "Taunt", "kind": "Taunt"}))

    def test_ownership_and_duplicates(self):
        self.assert_rejects("EffectDef/EFF.NEC.SK01: 소유권 충돌",
                            lambda t: t["EffectDef"].append({"id": "EFF.NEC.SK01", "displayName": "x", "kind": "Shield", "amount": 1}))
        self.assert_rejects("StatusDef/STATUS_BURN: 테이블 내 중복 ID",
                            lambda t: t["StatusDef"].append(dict(t["StatusDef"][0])))
        self.assert_rejects("전역 중복 ID",
                            lambda t: t["EffectDef"].append({"id": "NB.ALLY_ATK", "displayName": "x", "kind": "Shield", "amount": 1}))

    def test_effect_rows_wrong_type(self):
        self.assert_rejects("EFF.NB.ALLY_ATK.kind", lambda t: t["EffectDef"][0].update(kind="AtkUp"))
        self.assert_rejects("EFF.NB.PLAYER_SHIELD.amount", lambda t: t["EffectDef"][2].update(amount=-4))

    def test_required_fields(self):
        self.assert_rejects("NodeBuffDef/NB.ALLY_ATK: 필수 displayName", lambda t: t["NodeBuffDef"][0].pop("displayName"))
        self.assert_rejects("StatusDef/STATUS_BURN: 필수 kind", lambda t: t["StatusDef"][0].pop("kind"))

    def test_sheet_outside_domain(self):
        self.assert_rejects("statuses-buffs.xlsx/RelicDef: 도메인(IMP-042)이 소유하지 않은 시트",
                            lambda t: t.update(RelicDef=[{"id": "RD17-N01", "displayName": "x", "kind": "Normal"}]))


if __name__ == "__main__":
    unittest.main()
