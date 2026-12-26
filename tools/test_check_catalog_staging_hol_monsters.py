#!/usr/bin/env python3
"""IMP-040D (#199) HOL 몬스터 staging 계약과 RD-18 §6.9 (D-1 F21, D-2 OnSummonOrSelfRevived, D-3 7테이블·부활 트리거 보완, FIX-01~07) 테스트.

기대값은 RD-18 부록 §2, RD-15 R3-A·R3-E, RD-21 PACKAGE-02에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp040dHolMonsterDataContractTests.cs와 같다.
정적 데이터 계약만 검사한다. 16종 특성 실행은 RUNTIME-DEFERRED 후속 런타임 책임이다.
"""
from __future__ import annotations

import copy
import json
import pathlib
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
HOL_MON = STAGING / "monsters-hol.xlsx"
HOL_CARDS = STAGING / "cards-hol.xlsx"
CLASSES = STAGING / "classes.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "monsters-hol.xlsx"

F21_BRANCHES = [{
    "target": "RevivedAllyBundle",
    "when": {},
    "limit": "OncePerEntity",
    "steps": [
        {"op": "AllyAtkAdd", "to": "RevivedAlly", "amount": 2, "duration": "EntityOrBattleEnd"},
        {"op": "Shield", "to": "RevivedAlly", "amount": 3},
    ],
}]

OFFICIAL_MONSTERS = [
    ("SM01", "견습 기사", 6, 2, 0, 1, False, []),
    ("NM01", "이단 심판관", 6, 4, 0, 1, False, []),  # RD-21 PACKAGE-02: HP 5 -> 6
    ("NM02", "철퇴병", 7, 3, 0, 1, False, []),
    ("NM03", "고위 심판관", 7, 6, 0, 2, False, []),
    ("NM04", "빛의 창병", 9, 5, 0, 2, False, []),
    ("NM05", "방패병", 9, 2, 2, 2, True, []),
    ("NM06", "신성한 수도사", 5, 2, 1, 1, False, ["EFF.MON.HOL.NM06"]),
    ("NM07", "견습 사제", 5, 2, 0, 1, False, ["EFF.MON.HOL.NM07"]),
    ("NM08", "분향의 시종", 6, 2, 0, 1, False, ["EFF.MON.HOL.NM08"]),
    ("NM09", "구원자", 8, 3, 1, 2, False, ["EFF.MON.HOL.NM09"]),
    ("NM10", "성소 수호자", 8, 3, 1, 2, False, ["EFF.MON.HOL.NM10"]),
    ("NM11", "축복받은 성기사", 7, 5, 0, 2, False, ["EFF.MON.HOL.NM11"]),
    ("NM12", "성소 종지기", 6, 2, 0, 1, False, ["EFF.MON.HOL.NM12"]),
    ("NM13", "전장의 부제", 8, 4, 0, 2, False, ["EFF.MON.HOL.NM13"]),
    ("NM14", "순례의 수문장", 10, 2, 1, 2, True, ["EFF.MON.HOL.NM14"]),
    ("NM15", "서임 기사", 8, 4, 0, 2, False, ["EFF.MON.HOL.NM15"]),
    ("TP01", "발키리", 12, 8, 1, 3, False, ["EFF.MON.HOL.TP01.A", "EFF.MON.HOL.TP01.B"]),
    ("TP02", "대천사", 14, 5, 2, 3, False, ["EFF.MON.HOL.TP02.A", "EFF.MON.HOL.TP02.B"]),
    ("TP03", "성역 기사", 15, 6, 1, 3, True, ["EFF.MON.HOL.TP03.A", "EFF.MON.HOL.TP03.B"]),
]

EXPECTED_RK04_ELIGIBLE = [
    "RD15_M_HOL_NM10", "RD15_M_HOL_NM11", "RD15_M_HOL_NM14",
    "RD15_M_HOL_NM15", "RD15_M_HOL_TP01", "RD15_M_HOL_TP03",
]


def appendix_hol_monsters() -> dict[str, dict]:
    out = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 2.") or not raw.startswith("| `RD15_M_HOL_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        out[cols[0].strip("`")] = {
            "name": cols[1], "hp": int(cols[4]), "atk": int(cols[5]),
            "def": int(cols[6]), "cardId": cols[7].strip("`"),
        }
    return out


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class ExistingBypassDefectTests(unittest.TestCase):
    """D-3·FIX-05 기존 결함 2건 독립 검증 (monsters-hol.xlsx 무관)."""

    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx")) if p.name != DOM}

    def run_edit(self, edit):
        tables = copy.deepcopy(self.base)
        edit(tables)
        return validate_tables(tables)

    def test_defect1_floor_effect_and_relic_reject_monster_only_and_monster_domain(self):
        rep_floor = self.run_edit(lambda t: by_id(t["statuses-buffs.xlsx"]["FloorEffectDef"])["FD.CRUSADE_PRESSURE"].update({"effectId": "EFF.MON.ELE.FS03"}))
        self.assertTrue(has_error(rep_floor, "statuses-buffs.xlsx/FloorEffectDef/FD.CRUSADE_PRESSURE.effectId", "몬스터"), rep_floor["errors"])

        rep_relic = self.run_edit(lambda t: by_id(t["relics.xlsx"]["RelicDef"])["RD17-N01"].update({"effectId": "EFF.MON.BEA.NM06"}))
        self.assertTrue(has_error(rep_relic, "relics.xlsx/RelicDef/RD17-N01.effectId", "몬스터"), rep_relic["errors"])

    def test_defect2_non_monster_tables_reject_entity_combat_limit(self):
        rep_nb = self.run_edit(lambda t: by_id(t["statuses-buffs.xlsx"]["NodeBuffDef"])["NB.ALLY_ATK"].update({"effectId": "EFF.MON.BEA.NM09"}))
        self.assertTrue(has_error(rep_nb, "statuses-buffs.xlsx/NodeBuffDef/NB.ALLY_ATK.effectId", "몬스터"), rep_nb["errors"])

        rep_rel = self.run_edit(lambda t: by_id(t["relics.xlsx"]["RelicDef"])["RD17-N01"].update({"effectId": "EFF.MON.BEA.NM09"}))
        self.assertTrue(has_error(rep_rel, "relics.xlsx/RelicDef/RD17-N01.effectId", "몬스터"), rep_rel["errors"])

        # EnemyDef / BossPatternDef가 몬스터 전용·entityCombatLimit 효과를 참조하는 우회도 거부
        def add_enemy_ref(t):
            t["enemies.xlsx"] = {
                "EnemyDef": [{"id": "RD16-N01", "displayName": "적", "kind": "Normal", "hp": 10, "atk": 3, "def": 0,
                              "actionClass": "OtherSpecial", "effectId": "EFF.MON.BEA.NM09"}],
            }
        rep_ene = self.run_edit(add_enemy_ref)
        self.assertTrue(has_error(rep_ene, "enemies.xlsx/EnemyDef/RD16-N01.effectId", "몬스터"), rep_ene["errors"])


class HolMonsterWorkbookContractTests(unittest.TestCase):
    def test_19_monsters_and_16_effects_match_official_specs(self):
        self.assertTrue(HOL_MON.exists(), "monsters-hol.xlsx 파일이 없습니다.")
        appendix = appendix_hol_monsters()
        self.assertEqual(len(appendix), 19)

        wb = read_rows(HOL_MON)
        self.assertEqual(set(wb), {"AllyMonsterDef", "EffectDef"})
        monsters, effects = by_id(wb["AllyMonsterDef"]), by_id(wb["EffectDef"])
        self.assertEqual((len(monsters), len(effects)), (19, 16))
        self.assertEqual(set(monsters), set(appendix))

        cards = by_id([r for r in read_rows(HOL_CARDS)["CardDef"] + read_rows(CLASSES)["CardDef"]
                       if r["id"].startswith("RD15_C_HOL_") and r["kind"] == "Monster"])
        self.assertEqual(len(cards), 19)

        for code, name, hp, atk, df, cost, taunt, traits in OFFICIAL_MONSTERS:
            mid, cid = f"RD15_M_HOL_{code}", f"RD15_C_HOL_{code}"
            row = monsters[mid]
            self.assertEqual((row["displayName"], row["kind"], row["classId"], row["hp"], row["atk"], row["def"]),
                             (name, "Normal", "CLASS.HOL", hp, atk, df), mid)
            self.assertEqual(cards[cid]["monsterId"], mid, cid)
            self.assertEqual(cards[cid]["cost"], cost, cid)
            self.assertEqual(row.get("taunt"), "Defensive" if taunt else None, mid)
            if not traits:
                self.assertNotIn("effectId", row, mid)
                self.assertNotIn("effectIds", row, mid)
            elif len(traits) == 1:
                self.assertEqual(row.get("effectId"), traits[0], mid)
                self.assertNotIn("effectIds", row, mid)
            else:
                self.assertNotIn("effectId", row, mid)
                self.assertEqual(row.get("effectIds"), traits, mid)

        # 회복 7종·NM08 RemoveAllStacks·TP01.B F21·TP03.A 결합 트리거·RK04 적격 6종
        heals = sorted(eid for eid, r in effects.items() if r["kind"] == "Heal")
        self.assertEqual(heals, ["EFF.MON.HOL.NM06", "EFF.MON.HOL.NM07", "EFF.MON.HOL.NM09", "EFF.MON.HOL.NM15",
                                 "EFF.MON.HOL.TP01.A", "EFF.MON.HOL.TP02.A", "EFF.MON.HOL.TP02.B"])
        self.assertNotIn("amount", effects["EFF.MON.HOL.NM08"])
        self.assertEqual(effects["EFF.MON.HOL.NM08"]["sourceFilter"], "RemoveAllStacks")
        self.assertEqual(effects["EFF.MON.HOL.TP01.B"]["kind"], "Composite")
        self.assertEqual(effects["EFF.MON.HOL.TP01.B"]["originalCardCombatLimit"], 3)
        self.assertEqual(json.dumps(effects["EFF.MON.HOL.TP01.B"]["branches"], sort_keys=True),
                         json.dumps(F21_BRANCHES, sort_keys=True))
        self.assertEqual(effects["EFF.MON.HOL.TP03.A"]["triggerEvent"], "OnSummonOrSelfRevived")
        self.assertEqual(effects["EFF.MON.HOL.TP03.A"]["originalCardCombatLimit"], 2)

        own_revive = {"OnSelfRevived", "OnSummonOrSelfRevived"}
        eligible = sorted(mid for mid, m in monsters.items()
                          if any(effects[eid].get("triggerEvent") in own_revive
                                 for _, eid in staging.monster_effect_fields(m)))
        self.assertEqual(eligible, EXPECTED_RK04_ELIGIBLE)

    def test_staging_alone_pending_21_resolved_16_and_full_pending_1_resolved_783(self):
        alone = staging.validate_workbooks([HOL_MON])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["table_counts"], {"AllyMonsterDef": 19, "EffectDef": 16})
        self.assertEqual(len(alone["pending_external_references"]), 21)
        self.assertEqual(alone["resolved_internal_references"], 16)
        by_owner = {}
        for p in alone["pending_external_references"]:
            by_owner[p["owner_domain"]] = by_owner.get(p["owner_domain"], 0) + 1
        self.assertEqual(by_owner, {"classes.xlsx": 19, "statuses-buffs.xlsx": 2})

        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-039E~041C 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 467 + 50 + 11 + 26 + 12 + 25 + 53 + 20)  # IMP-040E: 11, IMP-041A: 26, IMP-041B: 12, IMP-041C: 25, IMP-043B: 53
        self.assertEqual((full["table_counts"]["AllyMonsterDef"], full["table_counts"]["EffectDef"]), (93 + 7, 162 + 21 + 4 + 6 + 2 + 10))
        # IMP-039E: CUR_001 해소, 공통 몬스터 7건 보류 (783 + 1 + 44 + 8 = 836)
        # IMP-040E: 공통 몬스터 7건(G10·G11·G09·G25·G26·G12·G01) 해소 + 특성 참조 4건 → 보류 0, 836 + 7 + 4 = 847
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 783 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66, IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6


def _mon(mid, **changes):
    def edit(t):
        r = by_id(t[DOM]["AllyMonsterDef"])[mid]
        for k, v in changes.items():
            if v is None:
                r.pop(k, None)
            else:
                r[k] = v
    return edit


def _eff(eid, **changes):
    def edit(t):
        r = by_id(t[DOM]["EffectDef"])[eid]
        for k, v in changes.items():
            if v is None:
                r.pop(k, None)
            else:
                r[k] = v
    return edit


REJECTIONS = [
    ("NM01 HP 5", _mon("RD15_M_HOL_NM01", hp=5), f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM01.hp", "공식 HOL 몬스터"),
    ("NM05 taunt missing", _mon("RD15_M_HOL_NM05", taunt=None), f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM05.taunt", "Defensive"),
    ("NM01 taunt extra", _mon("RD15_M_HOL_NM01", taunt="Defensive"), f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM01.taunt", "도발이 없습니다"),
    ("TP01 effectIds reversed", _mon("RD15_M_HOL_TP01", effectIds=["EFF.MON.HOL.TP01.B", "EFF.MON.HOL.TP01.A"]),
     f"{DOM}/AllyMonsterDef/RD15_M_HOL_TP01.effectIds", "공식 특성 목록"),
    ("SM01 extra cost", _mon("RD15_M_HOL_SM01", cost=1), f"{DOM}/AllyMonsterDef/RD15_M_HOL_SM01.cost", "승인되지 않은 필드"),
    ("NM01 HandlerId Revive", _mon("RD15_M_HOL_NM01", effectId="Revive"), f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM01.effectId", "특성 없는 공식 HOL 몬스터"),
    ("unregistered RD15_M_HOL_NM16", lambda t: t[DOM]["AllyMonsterDef"].append(
        {"id": "RD15_M_HOL_NM16", "displayName": "임의", "kind": "Normal", "classId": "CLASS.HOL", "hp": 5, "atk": 2, "def": 0}),
     f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM16.id", "공식 HOL 몬스터 19종"),
    ("unregistered EFF.MON.HOL.NM99", lambda t: t[DOM]["EffectDef"].append(
        {"id": "EFF.MON.HOL.NM99", "displayName": "임의", "kind": "Shield", "applicationMode": "Grant",
         "amount": 1, "triggerEvent": "OnSummon", "targetScope": "Self"}),
     f"{DOM}/EffectDef/EFF.MON.HOL.NM99.id", "공식 HOL 몬스터 특성 16종"),
    ("F21 bad limit", _eff("EFF.MON.HOL.TP01.B", originalCardCombatLimit=2), f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.originalCardCombatLimit", "3"),
    ("F21 extra entityCombatLimit", _eff("EFF.MON.HOL.TP01.B", entityCombatLimit=3), f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.entityCombatLimit", "허용되지 않는 필드"),
    ("F21 extra limitScope", _eff("EFF.MON.HOL.TP01.B", limitScope="Round"), f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.limitScope", "허용되지 않는 필드"),
    ("F21 reversed steps", _eff("EFF.MON.HOL.TP01.B", branches=[{
        "target": "RevivedAllyBundle", "when": {}, "limit": "OncePerEntity",
        "steps": [{"op": "Shield", "to": "RevivedAlly", "amount": 3}, {"op": "AllyAtkAdd", "to": "RevivedAlly", "amount": 2, "duration": "EntityOrBattleEnd"}]}]),
     f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.branches[0].steps", "AllyAtkAdd → Shield"),
    ("F21 missing OncePerEntity", _eff("EFF.MON.HOL.TP01.B", branches=[{
        "target": "RevivedAllyBundle", "when": {},
        "steps": [{"op": "AllyAtkAdd", "to": "RevivedAlly", "amount": 2, "duration": "EntityOrBattleEnd"}, {"op": "Shield", "to": "RevivedAlly", "amount": 3}]}]),
     f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.branches[0].limit", "한도"),
    ("F21 wrong amount", _eff("EFF.MON.HOL.TP01.B", branches=[{
        "target": "RevivedAllyBundle", "when": {}, "limit": "OncePerEntity",
        "steps": [{"op": "AllyAtkAdd", "to": "RevivedAlly", "amount": 2, "duration": "EntityOrBattleEnd"}, {"op": "Shield", "to": "RevivedAlly", "amount": 4}]}]),
     f"{DOM}/EffectDef/EFF.MON.HOL.TP01.B.branches[0].steps[1].amount", "3"),
    ("F21 on BEA ID", lambda t: by_id(t["monsters-bea.xlsx"]["EffectDef"])["EFF.MON.BEA.NM06"].update(
        {"kind": "Composite", "triggerEvent": "OtherAllyRevived", "targetScope": "RevivedAlly",
         "originalCardCombatLimit": 3, "successRule": "BundleTargetBuffed", "branches": copy.deepcopy(F21_BRANCHES),
         "amount": None}),
     "monsters-bea.xlsx/EffectDef/EFF.MON.BEA.NM06.branches", "EFF.MON.HOL.TP01.B"),
    ("TP03.A wrong trigger", _eff("EFF.MON.HOL.TP03.A", triggerEvent="OnSummon"), f"{DOM}/EffectDef/EFF.MON.HOL.TP03.A.triggerEvent", "OnSummonOrSelfRevived"),
    ("TP03.A wrong limit", _eff("EFF.MON.HOL.TP03.A", originalCardCombatLimit=3), f"{DOM}/EffectDef/EFF.MON.HOL.TP03.A.originalCardCombatLimit", "2"),
    ("NM06 skill targetScope", _eff("EFF.MON.HOL.NM06", targetScope="SelectedHealableAlly"),
     f"{DOM}/EffectDef/EFF.MON.HOL.NM06.targetScope", "OptionalSelectedOtherHealableAlly"),
    ("NM08 amount added", _eff("EFF.MON.HOL.NM08", amount=1), f"{DOM}/EffectDef/EFF.MON.HOL.NM08.amount", "승인되지 않은 필드"),
    ("NM08 wrong sourceFilter", _eff("EFF.MON.HOL.NM08", sourceFilter="AllyPoisonStackGtZero"), f"{DOM}/EffectDef/EFF.MON.HOL.NM08.sourceFilter", "RemoveAllStacks"),
    ("non-HOL revive trigger", lambda t: by_id(t["monsters-bea.xlsx"]["EffectDef"])["EFF.MON.BEA.NM06"].update({"triggerEvent": "OnSelfRevived"}),
     "monsters-bea.xlsx/EffectDef/EFF.MON.BEA.NM06.triggerEvent", "CLASS.HOL"),
    ("non-HOL CombatHeal", lambda t: by_id(t["monsters-nec.xlsx"]["EffectDef"])["EFF.MON.NEC.NM09"].update({"kind": "Heal"}),
     "monsters-nec.xlsx/AllyMonsterDef/RD15_M_NEC_NM09.effectId", "CombatHeal"),
    ("HOL monster refs F20", _mon("RD15_M_HOL_NM10", effectId="EFF.HOL.RK01"),
     f"{DOM}/AllyMonsterDef/RD15_M_HOL_NM10.effectId", "스킬 카드의 effectId 단독"),
    ("HOL card refs F21", lambda t: by_id(t["cards-hol.xlsx"]["CardDef"])["RD15_C_HOL_SK01"].update({"effectId": "EFF.MON.HOL.TP01.B"}),
     "cards-hol.xlsx/CardDef/RD15_C_HOL_SK01.effectId", "몬스터"),
    ("Relic refs EFF.MON.HOL.NM06", lambda t: by_id(t["relics.xlsx"]["RelicDef"])["RD17-N01"].update({"effectId": "EFF.MON.HOL.NM06"}),
     "relics.xlsx/RelicDef/RD17-N01.effectId", "몬스터"),
    ("FloorEffect refs F21", lambda t: by_id(t["statuses-buffs.xlsx"]["FloorEffectDef"])["FD.CRUSADE_PRESSURE"].update({"effectId": "EFF.MON.HOL.TP01.B"}),
     "statuses-buffs.xlsx/FloorEffectDef/FD.CRUSADE_PRESSURE.effectId", "몬스터"),
]


class HolMonsterMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if HOL_MON.exists():
            cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}
        else:
            cls.base = None

    def test_rejections_report_exact_location_and_reason(self):
        self.assertIsNotNone(self.base, "monsters-hol.xlsx 파일이 없습니다.")
        for name, edit, prefix, fragment in REJECTIONS:
            with self.subTest(case=name):
                tables = copy.deepcopy(self.base)
                edit(tables)
                for wb in tables.values():
                    for rows in wb.values():
                        for row in rows:
                            for k in [k for k, v in row.items() if v is None]:
                                row.pop(k, None)
                rep = validate_tables(tables)
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, prefix, fragment), (name, prefix, fragment, rep["errors"]))


if __name__ == "__main__":
    unittest.main()
