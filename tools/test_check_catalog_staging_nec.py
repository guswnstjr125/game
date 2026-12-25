#!/usr/bin/env python3
"""IMP-039A (#191) NEC 카드 staging 계약 및 RD-18 §6.2 복합 효과 F6~F9 회귀 테스트.

기대값은 RD-18 부록 §1·§2(ID·이름·비용·참조·획득 풀)와 RD-15 R3-B(효과 수치)에서 가져온다.
"""
from __future__ import annotations

import copy
import json
import pathlib
import re
import sys
import tempfile
import unittest

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
import export_game_data as exporter  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
NEC = STAGING / "cards-nec.xlsx"
CLASSES = STAGING / "classes.xlsx"
RELICS = STAGING / "relics.xlsx"
MONSTERS = STAGING / "monsters-nec.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

SACRIFICE_CARDS = {"GK01", "GK03", "GK04", "GK05", "GK06", "GK07"}
# IMP-040A P-2: 몬스터 카드 3행의 선택 희생 특성 (RD-18 §6.3). 후속 효과는 monsters-nec.xlsx 소유다.
MONSTER_SACRIFICE_CARDS = {"NM12": "EFF.MON.NEC.NM12", "NM13": "EFF.MON.NEC.NM13", "TP03": "EFF.MON.NEC.TP03.A"}

# RD-15 R3-B 확정 효과 (단일 kind 11종): kind, amount, statusId, tokenId, limitScope, limitCount
SINGLE_EFFECTS = {
    "EFF.NEC.SK01": ("Shield", 5, None, None, None, None),
    "EFF.NEC.SK02": ("ApplyStatus", 2, "STATUS_POISON", None, None, None),
    "EFF.NEC.SK04": ("ApplyStatus", 1, "STATUS_BIND", None, None, None),
    "EFF.NEC.SK05": ("Draw", 2, None, None, "Round", 1),
    "EFF.NEC.SK06": ("Shield", 3, None, None, None, None),
    "EFF.NEC.SK08": ("Damage", 6, None, None, None, None),
    "EFF.NEC.GK01": ("Draw", 2, None, None, "Round", 1),
    "EFF.NEC.GK02": ("CreateToken", 2, None, "RD15_M_NEC_TK01", None, None),
    "EFF.NEC.GK03": ("Damage", 4, None, None, None, None),
    "EFF.NEC.GK04": ("CrystalGain", 2, None, None, None, None),
    "EFF.NEC.GK05": ("ApplyStatus", 3, "STATUS_POISON", None, None, None),
}

# RD-15 R3-B 확정 효과 (복합 5종, RD-18 §6.2 F6~F9)
COMPOSITE_EFFECTS = {
    "EFF.NEC.SK03": [
        {"target": "LockedEnemyMonsters", "when": {"lockedCount": "One"},
         "steps": [{"op": "ApplyStatus", "statusId": "STATUS_POISON", "amount": 1}]},
        {"target": "LockedEnemyMonsters", "when": {"lockedCount": "TwoOrMore"},
         "steps": [{"op": "ApplyStatus", "statusId": "STATUS_POISON", "amount": 2}]},
    ],
    "EFF.NEC.SK07": [
        {"target": "SelectedDiscardCard", "when": {},
         "steps": [{"op": "MoveToHand", "cardFilter": "OriginalMonsterCard"}]},
    ],
    "EFF.NEC.GK06": [
        {"target": "AllySlots", "when": {},
         "steps": [{"op": "CreateToken", "tokenId": "RD15_M_NEC_TK02", "amount": 1, "slot": "SacrificeReserved",
                    "onCreated": [{"op": "Shield", "amount": 2}]}]},
    ],
    "EFF.NEC.GK07": [
        {"target": "OtherLivingAllies", "when": {}, "limit": "ActiveSameDefinition",
         "steps": [{"op": "AllyAtkAdd", "amount": 1, "duration": "NextRoundEnd"}]},
    ],
    "EFF.NEC.GK08": [
        {"target": "AllySlots", "when": {},
         "steps": [{"op": "CreateToken", "tokenChoices": ["RD15_M_NEC_TK01", "RD15_M_NEC_TK02", "RD15_M_NEC_TK03"],
                    "amount": 1, "slot": "FirstEmpty", "onCreated": [{"op": "Shield", "amount": 1}]}]},
    ],
}


def appendix_nec_cards() -> dict[str, dict]:
    """RD-18 부록 §1의 NEC 카드 행 (정식 ID, 이름, 구분, 비용, 참조, 획득 풀)."""
    cards = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 1.") or not raw.startswith("| `RD15_C_NEC_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        cid = cols[0].strip("`")
        cards[cid] = {"name": cols[1], "kind": cols[3], "cost": int(cols[4]),
                      "ref": cols[5].strip("`"), "pool": cols[6]}
    return cards


def read_rows(path: pathlib.Path) -> dict[str, list[dict]]:
    book = openpyxl.load_workbook(path, read_only=True)
    try:
        return {name: exporter.catalog_rows(book[name], f"{path.name}/{name}")[0] for name in book.sheetnames}
    finally:
        book.close()


def write_tables(path: pathlib.Path, tables: dict[str, list[dict]]) -> pathlib.Path:
    """행 딕셔너리를 staging 시트로 다시 쓴다 (배열 필드는 JSON 문자열)."""
    wb = openpyxl.Workbook()
    first = True
    for name, rows in tables.items():
        ws = wb.active if first else wb.create_sheet(title=name)
        ws.title = name
        first = False
        headers: list[str] = []
        for row in rows:
            headers.extend(key for key in row if key not in headers)
        ws.append(headers)
        for row in rows:
            out = []
            for key in headers:
                value = row.get(key)
                out.append(json.dumps(value, ensure_ascii=False) if isinstance(value, list) else value)
            ws.append(out)
    wb.save(path)
    wb.close()
    return path


def by_id(rows: list[dict]) -> dict[str, dict]:
    return {row["id"]: row for row in rows}


class NecWorkbookContractTests(unittest.TestCase):
    def test_card_rows_match_rd18_appendix_ids_names_costs_and_references(self):
        official = appendix_nec_cards()
        self.assertEqual(len(official), 36)
        start = {cid for cid, card in official.items() if card["pool"].startswith("시작 덱")}
        self.assertEqual(start, {"RD15_C_NEC_SM01", "RD15_C_NEC_SS01"})
        cards = by_id(read_rows(NEC)["CardDef"])
        self.assertEqual(set(cards), set(official) - start)
        self.assertEqual(len(cards), 34)
        self.assertEqual(sum(c["kind"] == "Monster" for c in cards.values()), 18)
        self.assertEqual(sum(c["kind"] == "Skill" for c in cards.values()), 16)
        for cid, card in cards.items():
            with self.subTest(card=cid):
                expected = official[cid]
                self.assertEqual(card["displayName"], expected["name"])
                self.assertEqual(card["kind"], expected["kind"])
                self.assertEqual(card["cost"], expected["cost"])
                self.assertEqual(card["classId"], "CLASS.NEC")
                if card["kind"] == "Monster":
                    self.assertEqual(card["monsterId"], expected["ref"])
                    self.assertNotIn("effectId", card)
                    follow = MONSTER_SACRIFICE_CARDS.get(cid.rsplit("_", 1)[1])
                    if follow:
                        self.assertEqual(card["effectIds"], ["Sacrifice", follow])
                    else:
                        self.assertNotIn("effectIds", card)
                else:
                    self.assertNotIn("monsterId", card)
                    effects = card.get("effectIds") or [card["effectId"]]
                    self.assertEqual([e for e in effects if e != "Sacrifice"], [expected["ref"]])

    def test_sacrifice_cards_lead_with_handler_and_only_tomb_pact_exhausts(self):
        cards = by_id(read_rows(NEC)["CardDef"])
        for cid, card in cards.items():
            with self.subTest(card=cid):
                suffix = cid.rsplit("_", 1)[1]
                if suffix in SACRIFICE_CARDS:
                    self.assertNotIn("effectId", card)
                    self.assertEqual(card["effectIds"], ["Sacrifice", f"EFF.NEC.{suffix}"])
                elif suffix in MONSTER_SACRIFICE_CARDS:
                    self.assertEqual(card["effectIds"], ["Sacrifice", MONSTER_SACRIFICE_CARDS[suffix]])
                else:
                    self.assertNotIn("Sacrifice", card.get("effectIds", []))
                    self.assertNotEqual(card.get("effectId"), "Sacrifice")
                self.assertEqual(card.get("exhaust", False), suffix == "GK04")

    def test_effect_rows_match_rd15_r3b(self):
        effects = by_id(read_rows(NEC)["EffectDef"])
        self.assertEqual(len(effects), 16)
        self.assertEqual(set(effects), set(SINGLE_EFFECTS) | set(COMPOSITE_EFFECTS))
        for eid, (kind, amount, status, token, scope, count) in SINGLE_EFFECTS.items():
            with self.subTest(effect=eid):
                row = effects[eid]
                self.assertEqual((row["kind"], row["amount"]), (kind, amount))
                self.assertEqual(row.get("statusId"), status)
                self.assertEqual(row.get("tokenId"), token)
                self.assertEqual(row.get("limitScope"), scope)
                self.assertEqual(row.get("limitCount"), count)
                self.assertNotIn("branches", row)
        for eid, branches in COMPOSITE_EFFECTS.items():
            with self.subTest(effect=eid):
                row = effects[eid]
                self.assertEqual(row["kind"], "Composite")
                self.assertEqual(row["branches"], branches)
        sk07 = effects["EFF.NEC.SK07"]
        self.assertEqual((sk07["limitScope"], sk07["limitCount"], sk07["successRule"]),
                         ("Round", 1, "CardMovedToHand"))

    def test_pools_follow_acquisition_column_and_start_skill_exception(self):
        official = appendix_nec_cards()
        pools = by_id(read_rows(NEC)["PoolDef"])
        self.assertEqual(set(pools), {"POOL.CLASS.NEC", "POOL.TOP.NEC"})
        class_pool = pools["POOL.CLASS.NEC"]["entries"]
        top_pool = pools["POOL.TOP.NEC"]["entries"]
        self.assertEqual(set(class_pool), {cid for cid, c in official.items()
                                           if c["pool"] in ("클래스 보상", "시작 덱·클래스 추가 획득")})
        self.assertEqual(len(class_pool), 32)
        self.assertIn("RD15_C_NEC_SS01", class_pool)
        self.assertNotIn("RD15_C_NEC_SM01", class_pool)
        self.assertEqual(set(top_pool), {cid for cid, c in official.items() if c["pool"] == "3층 TOP"})
        self.assertEqual(len(top_pool), 3)
        self.assertFalse(set(class_pool) & set(top_pool))


class NecStagingValidationTests(unittest.TestCase):
    def test_alone_tracks_exact_pending_externals(self):
        # IMP-040A 이후 몬스터 카드 3행의 희생 후속 효과(EFF.MON.NEC.*)는 등록표에 없는 monsters-nec.xlsx 소유라
        # 카드 파일만 검증하면 정확히 그 3건만 InvalidReference다 (RD-18 §6.3·§16.2). 나머지 보류 추적은 그대로다.
        report = staging.validate_workbooks([NEC])
        self.assertEqual(sorted(report["errors"]), sorted(
            f"cards-nec.xlsx/CardDef/RD15_C_NEC_{c}.effectIds[1]: 미등록 참조 '{e}'(Effect)."
            for c, e in MONSTER_SACRIFICE_CARDS.items()))
        pending = report["pending_external_references"]
        by_field: dict[str, int] = {}
        for item in pending:
            key = re.sub(r"\[\d+\]", "[]", item["field"])
            by_field[(key, item["owner_domain"])] = by_field.get((key, item["owner_domain"]), 0) + 1
        self.assertEqual(by_field, {
            ("classId", "classes.xlsx"): 34,
            ("monsterId", "monsters-nec.xlsx"): 18,
            ("entries[]", "classes.xlsx"): 1,
            ("statusId", "statuses-buffs.xlsx"): 3,
            ("tokenId", "monsters-nec.xlsx"): 1,
            ("branches[].steps[].statusId", "statuses-buffs.xlsx"): 2,
            ("branches[].steps[].tokenId", "monsters-nec.xlsx"): 1,
            ("branches[].steps[].tokenChoices[]", "monsters-nec.xlsx"): 3,
        })
        self.assertEqual(len(pending), 63)
        self.assertEqual(report["table_counts"], {"CardDef": 34, "EffectDef": 16, "PoolDef": 2})

    def test_with_classes_resolves_start_skill_and_class(self):
        report = staging.validate_workbooks([CLASSES, NEC, MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        # classes 8 + startRelicId 4 (IMP-109), NEC 카드 5 (몬스터·토큰 해소), NEC 몬스터 6 (상태)
        self.assertEqual(len(report["pending_external_references"]), 8 + 4 + 5 + 6)

    def test_with_classes_and_relics_resolves_start_skill_and_class(self):
        report = staging.validate_workbooks([CLASSES, NEC, MONSTERS, RELICS])
        self.assertTrue(report["ok"], report["errors"])
        self.assertEqual(len(report["pending_external_references"]), 8 + 5 + 6 + 3)  # classes 8, NEC 카드 5, NEC 몬스터 6, relics 3
        self.assertFalse(any(p["owner_domain"] == "classes.xlsx" for p in report["pending_external_references"]))

    def test_existing_composites_and_relics_still_validate(self):
        self.assertTrue(staging.validate_workbooks([CLASSES])["ok"])
        self.assertTrue(staging.validate_workbooks([RELICS])["ok"])


class NecMutationTests(unittest.TestCase):
    """잘못된 데이터 거부. 각 사례는 오류 필드 조각을 기대한다 (C# Imp039a 테스트와 같은 표)."""

    def setUp(self):
        self.tables = read_rows(NEC)
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def effect(self, tables, eid):
        return next(r for r in tables["EffectDef"] if r["id"] == eid)

    def card(self, tables, suffix):
        return next(r for r in tables["CardDef"] if r["id"] == f"RD15_C_NEC_{suffix}")

    def pool(self, tables, pid):
        return next(r for r in tables["PoolDef"] if r["id"] == pid)

    def errors_for(self, mutate, extra=()):
        tables = copy.deepcopy(self.tables)
        mutate(tables)
        path = write_tables(pathlib.Path(self.tmp.name) / "cards-nec.xlsx", tables)
        report = staging.validate_workbooks([*extra, path])
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, mutate, fragment, extra=()):
        errors = self.errors_for(mutate, extra)
        self.assertTrue(any(fragment in e for e in errors), errors)

    # --- F6 ---
    def test_f6_rejects_missing_branch_wrong_count_and_mixed_status(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"].pop(),
                            "EFF.NEC.SK03.branches")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][0]["when"].update(lockedCount="Two"),
                            "EFF.NEC.SK03.branches[0].when")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][1]["steps"][0].update(statusId="STATUS_BURN"),
                            "EFF.NEC.SK03.branches")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][0]["steps"][0].pop("statusId"),
                            "EFF.NEC.SK03.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][0].update(target="SelectedLivingAlly"),
                            "EFF.NEC.SK03.branches")

    # --- F7 ---
    def test_f7_rejects_filter_and_round_limit_changes(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK07")["branches"][0]["steps"][0].update(cardFilter="AnyCard"),
                            "EFF.NEC.SK07.branches[0].steps[0].cardFilter")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK07").pop("limitScope"), "EFF.NEC.SK07.limitScope")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK07").update(limitScope="Combat"), "EFF.NEC.SK07.limitScope")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK07").update(limitCount=2), "EFF.NEC.SK07.limitCount")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07").update(limitScope="Round", limitCount=1,
                                                                             successRule="CardMovedToHand"),
                            "EFF.NEC.GK07.limitScope")

    # --- F8 ---
    def test_f8_rejects_token_shape_slot_and_follow_up_changes(self):
        def both(t):
            self.effect(t, "EFF.NEC.GK06")["branches"][0]["steps"][0]["tokenChoices"] = ["RD15_M_NEC_TK01", "RD15_M_NEC_TK02"]
        self.assert_rejects(both, "EFF.NEC.GK06.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK06")["branches"][0]["steps"][0].pop("tokenId"),
                            "EFF.NEC.GK06.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK08")["branches"][0]["steps"][0].update(
            tokenChoices=["RD15_M_NEC_TK01", "RD15_M_NEC_TK01"]), "EFF.NEC.GK08.branches[0].steps[0].tokenChoices")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK08")["branches"][0]["steps"][0].update(
            tokenChoices=["RD15_M_NEC_TK01"]), "EFF.NEC.GK08.branches[0].steps[0].tokenChoices")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK06")["branches"][0]["steps"][0].update(slot="Anywhere"),
                            "EFF.NEC.GK06.branches[0].steps[0].slot")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK06")["branches"][0]["steps"][0].update(
            onCreated=[{"op": "Heal", "amount": 2}]), "EFF.NEC.GK06.branches[0].steps[0].onCreated")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK06")["branches"][0]["steps"][0].update(onCreated=[]),
                            "EFF.NEC.GK06.branches[0].steps[0].onCreated")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK08")["branches"][0]["steps"][0].update(amount=0),
                            "EFF.NEC.GK08.branches[0].steps[0].amount")

    def test_malformed_values_are_errors_not_crashes(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][0].update(target=["LockedEnemyMonsters"]),
                            "EFF.NEC.SK03.branches")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK03")["branches"][0]["steps"][0].update(statusId=["STATUS_POISON"]),
                            "EFF.NEC.SK03.branches[0].steps[0].statusId")
        self.assert_rejects(lambda t: self.pool(t, "POOL.TOP.NEC")["entries"].append({"id": "x"}), "POOL.TOP.NEC.entries")

    # --- F9 ---
    def test_f9_rejects_lifetime_and_stacking_changes(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07")["branches"][0]["steps"][0].update(duration="RoundEnd"),
                            "EFF.NEC.GK07.branches[0].steps[0].duration")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07")["branches"][0].pop("limit"),
                            "EFF.NEC.GK07.branches[0].limit")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07")["branches"][0]["steps"].append({"op": "Shield", "amount": 1}),
                            "EFF.NEC.GK07.branches[0].steps")

    def test_new_vocabulary_stays_out_of_existing_families(self):
        atk = {"target": "SelectedLivingAlly", "when": {}, "limit": "ActiveSameDefinition",
               "steps": [{"op": "AllyAtkAdd", "amount": 1, "duration": "NextRoundEnd"}]}
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07").update(branches=[atk]),
                            "EFF.NEC.GK07.branches[0].steps[0].duration")
        moved = {"target": "SelectedLivingAlly", "when": {}, "limit": "ActiveSameDefinition",
                 "steps": [{"op": "MoveToHand", "cardFilter": "OriginalMonsterCard"}]}
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK07").update(branches=[moved]),
                            "EFF.NEC.GK07.branches[0].steps")

    # --- tokenId (단일 kind) ---
    def test_create_token_requires_registered_token_reference(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK02").pop("tokenId"), "EFF.NEC.GK02.tokenId")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK02").update(tokenId="RD15_M_NEC_NM01"),
                            "EFF.NEC.GK02.tokenId")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK02").update(tokenId="RD15_M_NEC_TK99"),
                            "EFF.NEC.GK02.tokenId")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.GK08")["branches"][0]["steps"][0].update(
            tokenChoices=["RD15_M_NEC_TK01", "RD15_C_NEC_NM01"]), "tokenChoices[1]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK01").update(tokenId="RD15_M_NEC_TK01"),
                            "EFF.NEC.SK01.tokenId")

    # --- 희생 위치·클래스 권한·공용 우회 ---
    def test_sacrifice_position_and_companion(self):
        self.assert_rejects(lambda t: self.card(t, "GK01").update(effectIds=["EFF.NEC.GK01", "Sacrifice"]),
                            "RD15_C_NEC_GK01.effectIds")
        self.assert_rejects(lambda t: self.card(t, "GK01").update(effectIds=["Sacrifice", "Sacrifice", "EFF.NEC.GK01"]),
                            "RD15_C_NEC_GK01.effectIds")
        def only(t):
            card = self.card(t, "GK01")
            card.pop("effectIds")
            card["effectId"] = "Sacrifice"
        self.assert_rejects(only, "RD15_C_NEC_GK01.effectId")

    def test_sacrifice_only_effects_cannot_be_reached_without_sacrifice(self):
        def bypass_reward(t):
            card = self.card(t, "SK01")
            card["effectId"] = "EFF.NEC.GK01"
        self.assert_rejects(bypass_reward, "RD15_C_NEC_SK01.effectId")
        def bypass_reserved(t):
            card = self.card(t, "GK06")
            card.pop("effectIds")
            card["effectId"] = "EFF.NEC.GK06"
        self.assert_rejects(bypass_reserved, "RD15_C_NEC_GK06.effectId")

    def test_shared_common_effect_after_sacrifice_does_not_block_other_cards(self):
        def shared(t):
            self.card(t, "GK01")["effectIds"] = ["Sacrifice", "EFF.DAMAGE.BASE3"]
        tables = copy.deepcopy(self.tables)
        shared(tables)
        path = write_tables(pathlib.Path(self.tmp.name) / "cards-nec.xlsx", tables)
        report = staging.validate_workbooks([CLASSES, path])
        self.assertFalse(any("RD15_C_COM_SS01" in e for e in report["errors"]), report["errors"])

    def test_class_permission_for_cards_effects_and_handlers(self):
        self.assert_rejects(lambda t: self.card(t, "GK01").update(classId="CLASS.ELE"), "RD15_C_NEC_GK01.effectIds")
        self.assert_rejects(lambda t: self.card(t, "SK01").update(classId="COM"), "RD15_C_NEC_SK01.effectId")

    # PM-CHECK-01: 시작 스킬 복합 효과 안의 전용 능력(회복·진화)도 RD-08 §4.1·P03·P04 클래스 권한을 따른다.
    def test_start_skill_ability_effects_follow_rd08_class_permission(self):
        for effect_id in ("EFF.HOL.LIGHT", "EFF.BEA.SEED"):
            self.assert_rejects(lambda t, e=effect_id: self.card(t, "SK01").update(effectId=e),
                                f"RD15_C_NEC_SK01.effectId: '{effect_id}'", extra=(CLASSES,))
        tmp = pathlib.Path(self.tmp.name) / "heal"
        tmp.mkdir()
        classes = read_rows(CLASSES)
        next(r for r in classes["CardDef"] if r["id"] == "RD15_C_COM_SS01").update(effectId="EFF.HOL.LIGHT")
        self.assert_rejects(lambda t: None, "RD15_C_COM_SS01.effectId: 'EFF.HOL.LIGHT'",
                            extra=(write_tables(tmp / "classes.xlsx", classes),))
        self.assert_rejects(lambda t: self.effect(t, "EFF.NEC.SK01").update(kind="Heal"),
                            "RD15_C_NEC_SK01.effectId: 'EFF.NEC.SK01'", extra=(CLASSES,))

    def test_start_skill_effects_without_class_ability_stay_reusable(self):
        for effect_id in ("EFF.NEC.BLOOD_MARK", "EFF.ATK.ROUND1", "EFF.SHIELD.ALLY4"):
            tables = copy.deepcopy(self.tables)
            self.card(tables, "SK01").update(effectId=effect_id)
            path = write_tables(pathlib.Path(self.tmp.name) / "cards-nec.xlsx", tables)
            report = staging.validate_workbooks([CLASSES, path])
            self.assertFalse(any("RD15_C_NEC_SK01" in e for e in report["errors"]), (effect_id, report["errors"]))
        self.assertTrue(staging.validate_workbooks([CLASSES, NEC, MONSTERS])["ok"])

    def test_common_card_cannot_borrow_nec_sacrifice_effect(self):
        tmp = pathlib.Path(self.tmp.name) / "common"
        tmp.mkdir()
        classes = read_rows(CLASSES)
        next(r for r in classes["CardDef"] if r["id"] == "RD15_C_COM_SS01").update(effectId="EFF.NEC.GK05")
        bad_classes = write_tables(tmp / "classes.xlsx", classes)
        self.assert_rejects(lambda t: None, "RD15_C_COM_SS01.effectId", extra=(bad_classes,))

    def test_pools_enforce_class_top_and_start_card_rules(self):
        self.assert_rejects(lambda t: self.pool(t, "POOL.CLASS.NEC")["entries"].append("RD15_C_NEC_TP01"),
                            "POOL.CLASS.NEC.entries")
        self.assert_rejects(lambda t: self.pool(t, "POOL.TOP.NEC")["entries"].append("RD15_C_NEC_SK01"),
                            "POOL.TOP.NEC.entries")
        self.assert_rejects(lambda t: self.pool(t, "POOL.CLASS.NEC")["entries"].append("RD15_C_NEC_SM01"),
                            "POOL.CLASS.NEC.entries", extra=(CLASSES,))
        self.assert_rejects(lambda t: self.pool(t, "POOL.CLASS.NEC")["entries"].append("RD15_C_ELE_SS01"),
                            "POOL.CLASS.NEC.entries", extra=(CLASSES,))
        self.assert_rejects(lambda t: self.card(t, "NM01").update(classId="CLASS.ELE"), "POOL.CLASS.NEC.entries")

    def test_ownership_and_duplicate_start_cards_are_rejected(self):
        def dup(t):
            t["CardDef"].append({"id": "RD15_C_NEC_SS01", "displayName": "피의 의식", "kind": "Skill",
                                 "classId": "CLASS.NEC", "cost": 1, "effectId": "EFF.NEC.BLOOD_MARK"})
        self.assert_rejects(dup, "RD15_C_NEC_SS01")
        def foreign(t):
            t["EffectDef"].append({"id": "EFF.NEC.BLOOD_MARK", "displayName": "피의 의식", "kind": "Shield", "amount": 1})
        self.assert_rejects(foreign, "EFF.NEC.BLOOD_MARK")
        self.assert_rejects(lambda t: self.card(t, "NM01").update(monsterId="NEC_MON_001"), "RD15_C_NEC_NM01.monsterId")


if __name__ == "__main__":
    unittest.main()
