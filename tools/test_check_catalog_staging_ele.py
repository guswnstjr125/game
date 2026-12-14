#!/usr/bin/env python3
"""IMP-039B (#192) ELE 카드 staging 계약 및 RD-18 §6.4 복합 효과 F10~F13 회귀 테스트.

기대값은 RD-18 부록 §1·§6(ID·이름·비용·참조·획득 풀·레시피)과 RD-15 R3-C(효과 수치)에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp039bEleCardDataContractTests.cs와 같다 (C#·Python 판정 일치).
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
ELE = STAGING / "cards-ele.xlsx"
NEC = STAGING / "cards-nec.xlsx"
CLASSES = STAGING / "classes.xlsx"
MONSTERS_NEC = STAGING / "monsters-nec.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

EXHAUST_CARDS = {"GK04", "GK05", "GK06"}

# RD-15 R3-C 기믹 스킬 융합 레시피 (FIX-02: 카드별 승인 목록과 정확히 일치)
RECIPES = {
    "EFF.ELE.GK01": ["FUS.ELE.01", "FUS.ELE.03", "FUS.ELE.04"],
    "EFF.ELE.GK02": ["FUS.ELE.02", "FUS.ELE.05", "FUS.ELE.06"],
    "EFF.ELE.GK03": ["FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.07"],
    "EFF.ELE.GK04": ["FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.03", "FUS.ELE.04", "FUS.ELE.05", "FUS.ELE.06", "FUS.ELE.07"],
}

# RD-15 R3-C 단일 kind 4종: kind, amount, triggerEvent, targetScope, sourceFilter, statusId
SINGLE_EFFECTS = {
    "EFF.ELE.SK01": ("ApplyStatus", 3, "CardPlayConfirmed", "EnemyOne", None, "STATUS_BURN"),
    "EFF.ELE.SK02": ("Shield", 5, "CardPlayConfirmed", "AllyOne", "ShieldAbsorbAndExpire", None),
    "EFF.ELE.SK06": ("ApplyStatus", 2, "CardPlayConfirmed", "AllEnemyMonsters", None, "STATUS_BURN"),
    "EFF.ELE.GK07": ("Shield", 7, "CardPlayConfirmed", "SelectedLivingAllyFusionResult", "ShieldAbsorbAndExpire", None),
}


def fuse(eid):
    return [{"target": "FusionRecipeSelection", "when": {}, "steps": [{"op": "Fuse", "recipeIds": RECIPES[eid]}]}]


# RD-18 §6.4 승인 형태 (PM-CHECK-01 C1~C3, EXEC-02 사용자 A안 승인)
COMPOSITE_EFFECTS = {
    "EFF.ELE.GK01": fuse("EFF.ELE.GK01"),
    "EFF.ELE.GK02": fuse("EFF.ELE.GK02"),
    "EFF.ELE.GK03": fuse("EFF.ELE.GK03"),
    "EFF.ELE.GK04": fuse("EFF.ELE.GK04"),
    "EFF.ELE.SK03": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "RemoveStatus", "to": "SelectedEnemy", "statusId": "STATUS_BURN", "maxAmount": 3},
        {"op": "Shield", "to": "SelectedAlly", "amountPerRemoved": 2}]}],
    "EFF.ELE.SK04": [{"target": "PreSelectedSequence", "when": {}, "limit": "ActiveSameDefinition", "steps": [
        {"op": "AllyAtkAdd", "to": "SelectedAlly", "amount": 3, "duration": "NextRoundEnd"},
        {"op": "ApplyStatus", "to": "SelectedAlly", "statusId": "STATUS_BURN", "amount": 2}]}],
    "EFF.ELE.SK05": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Damage", "to": "SelectedEnemy", "amount": 6, "mode": "SkillDamageFormula"},
        {"op": "Damage", "to": "RemainingEnemyMonsters", "amount": 3, "mode": "SkillDamageFormula", "after": "Killed"}]}],
    "EFF.ELE.SK07": [{"target": "PreSelectedSequence", "when": {"precondition": "SelectedAllyHasStatus"}, "steps": [
        {"op": "RemoveStatus", "to": "SelectedAlly", "statusId": "STATUS_BURN", "all": True},
        {"op": "Shield", "to": "SelectedAlly", "amount": 3}]}],
    "EFF.ELE.SK08": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Draw", "to": "Player", "amount": 1},
        {"op": "Shield", "to": "SelectedAlly", "amount": 2}]}],
    "EFF.ELE.GK08": [{"target": "PreSelectedSequence", "when": {"precondition": "LivingAllyFusionResult"}, "steps": [
        {"op": "Damage", "to": "SelectedEnemy", "amount": 7, "mode": "SkillDamageFormula"},
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BURN", "amount": 2, "after": "Survived"}]}],
    "EFF.ELE.GK05": [{"target": "SelectedDiscardFusionMaterial", "when": {}, "steps": [
        {"op": "MoveToHand", "cardFilter": "FusionMaterialMonsterCard"}]}],
    "EFF.ELE.GK06": [{"target": "DrawPileTop", "when": {}, "steps": [
        {"op": "MoveToHand", "cardFilter": "FusionMaterialMonsterCard", "depth": 3}]}],
}


def appendix_ele_cards() -> dict[str, dict]:
    """RD-18 부록 §1의 ELE 카드 행 (정식 ID, 이름, 구분, 비용, 참조, 획득 풀)."""
    cards = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 1.") or not raw.startswith("| `RD15_C_ELE_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        cards[cols[0].strip("`")] = {"name": cols[1], "kind": cols[3], "cost": int(cols[4]),
                                     "ref": cols[5].strip("`"), "pool": cols[6]}
    return cards


def pending_breakdown(report) -> dict:
    out: dict = {}
    for item in report["pending_external_references"]:
        key = (re.sub(r"\[\d+\]", "[]", item["field"]), item["owner_domain"])
        out[key] = out.get(key, 0) + 1
    return out


class EleWorkbookContractTests(unittest.TestCase):
    def test_card_rows_match_rd18_appendix_ids_names_costs_and_references(self):
        official = appendix_ele_cards()
        self.assertEqual(len(official), 43)
        start = {cid for cid, card in official.items() if card["pool"].startswith("시작 덱")}
        self.assertEqual(start, {"RD15_C_ELE_SM01", "RD15_C_ELE_SS01"})
        cards = by_id(read_rows(ELE)["CardDef"])
        self.assertEqual(set(cards), set(official) - start)
        kinds = {}
        for cid, card in cards.items():
            suffix = cid.rsplit("_", 1)[1]
            kinds[suffix[:2]] = kinds.get(suffix[:2], 0) + 1
            expected = official[cid]
            self.assertEqual(card["displayName"], expected["name"], cid)
            self.assertEqual(card["kind"], expected["kind"], cid)
            self.assertEqual(card["cost"], expected["cost"], cid)
            self.assertEqual(card["classId"], "CLASS.ELE", cid)
            self.assertNotIn("effectIds", card, cid)
            self.assertNotIn("sacrificeMin", card, cid)
            if card["kind"] == "Monster":
                self.assertEqual(card["monsterId"], expected["ref"], cid)
                self.assertNotIn("effectId", card, cid)
            else:
                self.assertNotIn("monsterId", card, cid)
                self.assertEqual(card["effectId"], expected["ref"], cid)
            self.assertEqual(card.get("exhaust") is True, suffix in EXHAUST_CARDS, cid)
        # 일반 15, TOP 3, 융합 결과 7, 스킬 16 (SK 8 + GK 8)
        self.assertEqual(kinds, {"NM": 15, "TP": 3, "FS": 7, "SK": 8, "GK": 8})
        self.assertEqual(len(cards), 41)

    def test_effect_rows_match_rd15_r3c_and_approved_shapes(self):
        effects = by_id(read_rows(ELE)["EffectDef"])
        self.assertEqual(len(effects), 16)
        self.assertEqual(set(effects), set(SINGLE_EFFECTS) | set(COMPOSITE_EFFECTS))
        for eid, (kind, amount, trigger, scope, source, status) in SINGLE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual((row["kind"], row["amount"], row["triggerEvent"], row["targetScope"]),
                             (kind, amount, trigger, scope), eid)
            self.assertEqual(row.get("sourceFilter"), source, eid)
            self.assertEqual(row.get("statusId"), status, eid)
            self.assertEqual(row.get("applicationMode"), "Grant", eid)
            self.assertNotIn("branches", row, eid)
        for eid, branches in COMPOSITE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual(row["kind"], "Composite", eid)
            self.assertEqual(set(row), {"id", "displayName", "kind", "branches"}, eid)
            self.assertEqual(row["branches"], branches, eid)

    def test_pools_follow_acquisition_column_and_start_skill_exception(self):
        official = appendix_ele_cards()
        pools = by_id(read_rows(ELE)["PoolDef"])
        self.assertEqual(set(pools), {"POOL.CLASS.ELE", "POOL.TOP.ELE"})
        reward = pools["POOL.CLASS.ELE"]["entries"]
        top = pools["POOL.TOP.ELE"]["entries"]
        self.assertEqual(set(reward), {cid for cid, c in official.items()
                                       if c["pool"] in ("클래스 보상", "시작 덱·클래스 추가 획득")})
        self.assertEqual(len(reward), 32)
        self.assertIn("RD15_C_ELE_SS01", reward)
        self.assertNotIn("RD15_C_ELE_SM01", reward)
        self.assertEqual(set(top), {cid for cid, c in official.items() if c["pool"] == "3층 TOP"})
        fusion_only = {cid for cid, c in official.items() if c["pool"] == "융합 전용"}
        self.assertEqual(len(fusion_only), 7)
        self.assertFalse(fusion_only & (set(reward) | set(top)))

    def test_alone_tracks_exact_pending_externals(self):
        report = staging.validate_workbooks([ELE])
        self.assertEqual(report["errors"], [])
        self.assertEqual(pending_breakdown(report), {
            ("classId", "classes.xlsx"): 41,
            ("monsterId", "monsters-ele.xlsx"): 25,
            ("entries[]", "classes.xlsx"): 1,
            ("statusId", "statuses-buffs.xlsx"): 2,
            ("branches[].steps[].statusId", "statuses-buffs.xlsx"): 4,
            ("branches[].steps[].recipeIds[]", "monsters-ele.xlsx"): 16,
        })
        self.assertEqual(len(report["pending_external_references"]), 89)
        self.assertTrue(all(p["expected_kind"] == "FusionRecipe" for p in report["pending_external_references"]
                            if "recipeIds" in p["field"]))
        self.assertEqual(report["table_counts"], {"CardDef": 41, "EffectDef": 16, "PoolDef": 2})

    def test_with_classes_resolves_element_transform_cards(self):
        classes_only = staging.validate_workbooks([CLASSES])
        transform = [p for p in classes_only["pending_external_references"] if p["owner_domain"] == "cards-ele.xlsx"]
        self.assertEqual(sorted(p["target_id"] for p in transform),
                         [f"RD15_C_ELE_NM0{i}" for i in (4, 5, 6, 7)])
        report = staging.validate_workbooks([CLASSES, ELE])
        self.assertTrue(report["ok"], report["errors"])
        pending = report["pending_external_references"]
        self.assertFalse(any(p["owner_domain"] in ("cards-ele.xlsx", "classes.xlsx") for p in pending))
        self.assertEqual(len(pending), len(classes_only["pending_external_references"]) - 4 + 25 + 6 + 16)

    def test_full_directory_validates(self):
        report = staging.validate_workbooks(sorted(STAGING.glob("*.xlsx")))
        self.assertTrue(report["ok"], report["errors"])
        self.assertFalse(any(p["owner_domain"] == "cards-ele.xlsx" for p in report["pending_external_references"]))

    def test_nec_data_still_validates_unchanged(self):
        self.assertTrue(staging.validate_workbooks([CLASSES, NEC, MONSTERS_NEC, ELE])["ok"])


class EleMutationTests(unittest.TestCase):
    """잘못된 데이터 거부. 각 사례는 오류 필드 조각을 기대한다 (C# Imp039b 테스트와 같은 표)."""

    def setUp(self):
        self.tables = read_rows(ELE)
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def effect(self, tables, eid):
        return next(r for r in tables["EffectDef"] if r["id"] == eid)

    def card(self, tables, suffix):
        return next(r for r in tables["CardDef"] if r["id"] == f"RD15_C_ELE_{suffix}")

    def step(self, tables, eid, j=0):
        return self.effect(tables, eid)["branches"][0]["steps"][j]

    def errors_for(self, mutate, extra=()):
        tables = copy.deepcopy(self.tables)
        mutate(tables)
        path = write_tables(pathlib.Path(self.tmp.name) / "cards-ele.xlsx", tables)
        report = staging.validate_workbooks([*extra, path])
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, mutate, fragment, extra=()):
        errors = self.errors_for(mutate, extra)
        self.assertTrue(any(fragment in e for e in errors), errors)

    # --- F10 융합 레시피 선택 ---
    def test_f10_rejects_recipe_list_shape(self):
        ref = "EFF.ELE.GK01.branches[0].steps[0].recipeIds"
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK01").update(recipeIds=[]), ref)
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK01").update(
            recipeIds=["FUS.ELE.01", "FUS.ELE.01", "FUS.ELE.03"]), ref)
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK01").update(recipeIds="FUS.ELE.01"), ref)
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK01").update(recipeIds=["FUS.ELE.01", 3, "FUS.ELE.04"]), ref)

    def test_f10_fix02_recipe_lists_must_match_exactly(self):
        for eid, recipes in RECIPES.items():
            ref = f"{eid}.branches[0].steps[0].recipeIds"
            missing = recipes[:-1]
            added = recipes + [r for r in RECIPES["EFF.ELE.GK04"] if r not in recipes][:1]
            replaced = recipes[:-1] + [r for r in RECIPES["EFF.ELE.GK04"] if r not in recipes][:1]
            reordered = list(reversed(recipes))
            for bad in (missing, replaced, reordered) + ((added,) if eid != "EFF.ELE.GK04" else ()):
                if bad:
                    self.assert_rejects(lambda t, eid=eid, bad=bad: self.step(t, eid).update(recipeIds=bad), ref)

    def test_f10_rejects_unregistered_and_legacy_recipes(self):
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK04").update(
            recipeIds=RECIPES["EFF.ELE.GK04"][:6] + ["FUS.ELE.99"]), "미등록 참조 'FUS.ELE.99'(FusionRecipe)")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK04").update(
            recipeIds=RECIPES["EFF.ELE.GK04"][:6] + ["FUS_004"]), "미등록 참조 'FUS_004'(FusionRecipe)")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK04").update(
            recipeIds=RECIPES["EFF.ELE.GK04"][:6] + ["RD15_M_ELE_FS01"]), "종류 불일치 (기대 FusionRecipe")

    def test_f10_rejects_branch_and_step_shape(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK02")["branches"][0].update(when={"subject": "Other"}),
                            "EFF.ELE.GK02.branches[0].when")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK02")["branches"][0].update(limit="ActiveSameDefinition"),
                            "EFF.ELE.GK02.branches[0].limit")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK02")["branches"].append(
            copy.deepcopy(self.effect(t, "EFF.ELE.GK02")["branches"][0])), "EFF.ELE.GK02.branches")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK02").update(op="Fusion"),
                            "EFF.ELE.GK02.branches[0].steps[0].op")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK02").update(amount=1),
                            "EFF.ELE.GK02.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK02")["branches"][0]["steps"].append({"op": "Shield", "amount": 1}),
                            "EFF.ELE.GK02.branches[0].steps")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK03").update(limitScope="Round", limitCount=1,
                                                                             successRule="CardMovedToHand"),
                            "EFF.ELE.GK03.limitScope")

    def test_f10_official_effect_must_stay_fusion_family(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK01").update(branches=COMPOSITE_EFFECTS["EFF.ELE.GK05"]),
                            "EFF.ELE.GK01.branches")

    # --- F11 지정 대상 순차 효과 ---
    def test_f11_rejects_unapproved_combinations(self):
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK03", 1).update(to="SelectedEnemy"),
                            "EFF.ELE.SK03.branches[0].steps")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK08", 0).update(op="Heal"),
                            "EFF.ELE.SK08.branches[0].steps")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK08")["branches"][0]["steps"].append(
            {"op": "Shield", "to": "SelectedAlly", "amount": 1}), "EFF.ELE.SK08.branches[0].steps")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK08")["branches"][0]["steps"].pop(),
                            "EFF.ELE.SK08.branches[0].steps")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK05", 0).pop("to"), "EFF.ELE.SK05.branches[0].steps")

    def test_f11_after_only_on_second_step_with_matching_result(self):
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK05", 0).update(after="Killed"),
                            "EFF.ELE.SK05.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK05", 1).update(after="Survived"),
                            "EFF.ELE.SK05.branches[0].steps[1].after")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK08", 1).update(after="Killed"),
                            "EFF.ELE.GK08.branches[0].steps[1].after")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK08", 1).pop("after"),
                            "EFF.ELE.GK08.branches[0].steps[1]")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK08", 1).update(after="Killed"),
                            "EFF.ELE.SK08.branches[0].steps[1]")

    def test_f11_amount_per_removed_only_after_capped_remove(self):
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK07", 1).update(amountPerRemoved=2),
                            "EFF.ELE.SK07.branches[0].steps[1]")
        def swap(t):
            s = self.step(t, "EFF.ELE.SK03", 1)
            s.pop("amountPerRemoved")
            s["amount"] = 2
        self.assert_rejects(swap, "EFF.ELE.SK03.branches[0].steps[1]")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK03", 1).update(amountPerRemoved=0),
                            "EFF.ELE.SK03.branches[0].steps[1].amountPerRemoved")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK03", 0).update(maxAmount="3"),
                            "EFF.ELE.SK03.branches[0].steps[0].maxAmount")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK07", 0).update(all=False),
                            "EFF.ELE.SK07.branches[0].steps[0].all")

    def test_f11_limit_and_next_round_end_only_in_atk_shape(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK04")["branches"][0].pop("limit"),
                            "EFF.ELE.SK04.branches[0].limit")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK04")["branches"][0].update(limit="OncePerEntity"),
                            "EFF.ELE.SK04.branches[0].limit")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK08")["branches"][0].update(limit="ActiveSameDefinition"),
                            "EFF.ELE.SK08.branches[0].limit")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK04", 0).update(duration="RoundEnd"),
                            "EFF.ELE.SK04.branches[0].steps[0].duration")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK05", 0).update(duration="NextRoundEnd"),
                            "EFF.ELE.SK05.branches[0].steps[0]")

    def test_f11_preconditions_and_damage_mode(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK07")["branches"][0].update(when={}),
                            "EFF.ELE.SK07.branches[0].when")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK08")["branches"][0].update(
            when={"precondition": "SelectedAllyHasStatus"}), "EFF.ELE.GK08.branches[0].when")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK05")["branches"][0].update(
            when={"precondition": "LivingAllyFusionResult"}), "EFF.ELE.SK05.branches[0].when")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK05", 0).update(mode="FixedShieldable"),
                            "EFF.ELE.SK05.branches[0].steps[0].mode")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK08", 0).pop("mode"),
                            "EFF.ELE.GK08.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK04", 1).update(statusId="STATUS_NOPE"),
                            "미등록 참조 'STATUS_NOPE'(Status)")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.SK03", 0).update(statusId="RD15_C_ELE_NM01"),
                            "종류 불일치 (기대 Status")

    # --- F12·F13 카드 이동 (FIX-01) ---
    def test_f12_f13_and_f7_filters_do_not_mix(self):
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK05").update(cardFilter="OriginalMonsterCard"),
                            "EFF.ELE.GK05.branches[0].steps[0].cardFilter")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK06").update(cardFilter="OriginalMonsterCard"),
                            "EFF.ELE.GK06.branches[0].steps[0].cardFilter")
        def f7_material(t):
            self.effect(t, "EFF.ELE.GK05").update(
                branches=[{"target": "SelectedDiscardCard", "when": {},
                           "steps": [{"op": "MoveToHand", "cardFilter": "FusionMaterialMonsterCard"}]}],
                limitScope="Round", limitCount=1, successRule="CardMovedToHand")
        self.assert_rejects(f7_material, "EFF.ELE.GK05.branches[0].steps[0].cardFilter")

    def test_f12_rejects_root_limits_depth_and_branch_limit(self):
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK05").update(limitScope="Round", limitCount=1,
                                                                             successRule="CardMovedToHand"),
                            "EFF.ELE.GK05.limitScope")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK05").update(depth=3), "EFF.ELE.GK05.branches[0].steps[0]")
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.GK05")["branches"][0].update(limit="ActiveSameDefinition"),
                            "EFF.ELE.GK05.branches[0].limit")
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK05").update(op="Draw"),
                            "EFF.ELE.GK05.branches[0].steps[0].op")

    def test_f13_depth_must_be_exactly_integer_three(self):
        ref = "EFF.ELE.GK06.branches[0].steps[0].depth"
        for bad in (0, 1, 2, 4, 10, "3", 3.0, 3.5, True, None, [3]):
            self.assert_rejects(lambda t, bad=bad: self.step(t, "EFF.ELE.GK06").update(depth=bad), ref)
        self.assert_rejects(lambda t: self.step(t, "EFF.ELE.GK06").pop("depth"), ref)

    # --- 카드 유형·클래스 권한 (FIX-05) ---
    def test_skill_composites_only_from_skill_card_sole_effect_id(self):
        def with_fusion_handler(t):
            card = self.card(t, "GK01")
            card.pop("effectId")
            card["effectIds"] = ["Fusion", "EFF.ELE.GK01"]
        self.assert_rejects(with_fusion_handler, "RD15_C_ELE_GK01.effectIds[1]")
        def with_sacrifice(t):
            card = self.card(t, "GK05")
            card.pop("effectId")
            card["effectIds"] = ["Sacrifice", "EFF.ELE.GK05"]
        self.assert_rejects(with_sacrifice, "RD15_C_ELE_GK05.effectIds[1]")
        self.assert_rejects(lambda t: self.card(t, "NM01").update(effectId="EFF.ELE.SK03"), "RD15_C_ELE_NM01.effectId")
        self.assert_rejects(lambda t: self.card(t, "GK06").update(effectIds=["EFF.ELE.GK06", "EFF.ELE.SK01"]),
                            "RD15_C_ELE_GK06.effectIds[0]")

    def test_other_class_cards_and_monsters_cannot_reference_ele_skill_composites(self):
        nec = read_rows(NEC)
        nec_card = next(r for r in nec["CardDef"] if r["id"] == "RD15_C_NEC_SK01")
        nec_card["effectId"] = "EFF.ELE.GK01"
        nec_path = write_tables(pathlib.Path(self.tmp.name) / "cards-nec.xlsx", nec)
        errors = staging.validate_workbooks([nec_path, ELE])["errors"]
        self.assertTrue(any("RD15_C_NEC_SK01.effectId: 'EFF.ELE.GK01'는 CLASS.ELE" in e for e in errors), errors)
        self.assertTrue(any("RD15_C_NEC_SK01.effectId" in e and "Fusion" in e for e in errors), errors)

        monsters = read_rows(MONSTERS_NEC)
        monster = next(r for r in monsters["AllyMonsterDef"] if r["id"] == "RD15_M_NEC_NM01")
        monster["effectId"] = "EFF.ELE.GK05"
        mon_path = write_tables(pathlib.Path(self.tmp.name) / "monsters-nec.xlsx", monsters)
        errors = staging.validate_workbooks([mon_path, ELE])["errors"]
        self.assertTrue(any("AllyMonsterDef/RD15_M_NEC_NM01.effectId" in e and "스킬 카드" in e for e in errors), errors)

    def test_fuse_step_is_fusion_class_ability(self):
        self.assertEqual(staging.effect_abilities({"kind": "Composite", "branches": COMPOSITE_EFFECTS["EFF.ELE.GK04"]}),
                         ["Fusion"])
        self.assertEqual(staging.ABILITY_CLASSES["Fusion"], ("CLASS.ELE", "CLASS.NEU"))
        for eid in ("EFF.ELE.SK03", "EFF.ELE.SK04", "EFF.ELE.GK05", "EFF.ELE.GK06"):
            self.assertEqual(staging.effect_abilities({"kind": "Composite", "branches": COMPOSITE_EFFECTS[eid]}), [], eid)

    # --- F1~F9 보존 ---
    def test_new_vocabulary_stays_out_of_existing_families(self):
        nec = read_rows(NEC)
        cases = [
            ("EFF.NEC.GK07", lambda r: r["branches"][0]["steps"][0].update(to="SelectedAlly"),
             "EFF.NEC.GK07.branches[0].steps[0]"),
            ("EFF.NEC.SK07", lambda r: r["branches"][0]["steps"][0].update(depth=3),
             "EFF.NEC.SK07.branches[0].steps[0]"),
            ("EFF.NEC.SK03", lambda r: r["branches"][0]["steps"][0].update(op="RemoveStatus"),
             "EFF.NEC.SK03.branches[0].steps[0].op"),
            ("EFF.NEC.GK08", lambda r: r["branches"][0]["steps"][0].update(op="Fuse"),
             "EFF.NEC.GK08.branches[0].steps[0].op"),
        ]
        for eid, mutate, fragment in cases:
            tables = copy.deepcopy(nec)
            mutate(next(r for r in tables["EffectDef"] if r["id"] == eid))
            path = write_tables(pathlib.Path(self.tmp.name) / "cards-nec.xlsx", tables)
            errors = staging.validate_workbooks([path])["errors"]
            self.assertTrue(any(fragment in e for e in errors), (eid, errors))
        mixed = [{"target": "PreSelectedSequence", "when": {}, "steps": COMPOSITE_EFFECTS["EFF.ELE.SK08"][0]["steps"]},
                 {"target": "SelectedLivingAlly", "when": {}, "limit": "ActiveSameDefinition",
                  "steps": [{"op": "AllyAtkAdd", "amount": 1, "duration": "RoundEnd"}]}]
        self.assert_rejects(lambda t: self.effect(t, "EFF.ELE.SK08").update(branches=mixed), "EFF.ELE.SK08.branches")


# PM-FIX-01: 클래스 카드 도메인 효과 소유권 (RD-18 §6.2·§6.4). C# Imp039b Staging_* 테스트와 같은 표.
ELE_OWNERSHIP_CASES = {"F10": "GK01", "F11": "SK03", "F12": "GK05", "F13": "GK06"}
NEC_OWNERSHIP_CASES = {"F6": ("SK03", "effectId"), "F7": ("SK07", "effectId"), "F8 Sacrifice 결합": ("GK06", "effectIds[1]"),
                       "F8 단독": ("GK08", "effectId"), "F9 Sacrifice 결합": ("GK07", "effectIds[1]")}
NON_ELE_CARD_CLASSES = ("CLASS.NEC", "CLASS.BEA", "CLASS.HOL", "COM", "CLASS.NEU")
NON_NEC_CARD_CLASSES = ("CLASS.ELE", "CLASS.BEA", "CLASS.HOL", "COM", "CLASS.NEU")


class ClassEffectOwnershipTests(unittest.TestCase):
    """클래스 카드 도메인이 소유한 효과는 같은 클래스 카드만 참조한다. 전용 능력(Fusion) 권한과 따로 검사한다."""

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def errors_with_class(self, source, card_id, class_id, extra=()):
        tables = read_rows(source)
        if class_id is not None:
            next(r for r in tables["CardDef"] if r["id"] == card_id)["classId"] = class_id
        path = write_tables(pathlib.Path(self.tmp.name) / source.name, tables)
        return staging.validate_workbooks([path, *extra])["errors"]

    def test_ele_skill_composites_only_for_ele_cards(self):
        for family, suffix in ELE_OWNERSHIP_CASES.items():
            card_id = f"RD15_C_ELE_{suffix}"
            ownership = f"CardDef/{card_id}.effectId: 'EFF.ELE.{suffix}'는 CLASS.ELE 카드만"
            self.assertFalse(any(ownership in e for e in self.errors_with_class(ELE, card_id, None)), family)
            for class_id in NON_ELE_CARD_CLASSES:
                with self.subTest(family=family, class_id=class_id):
                    errors = self.errors_with_class(ELE, card_id, class_id)
                    self.assertTrue(any(ownership in e for e in errors), errors)
                    # staging은 NEU 카드 자체도 거부한다(classId). 소유권 오류와 별개다.
                    neu = any(f"CardDef/{card_id}.classId: CLASS.NEU" in e for e in errors)
                    self.assertEqual(class_id == "CLASS.NEU", neu, errors)
                    if family == "F10":
                        fusion = any(f"CardDef/{card_id}.effectId" in e and "전용 능력 Fusion" in e for e in errors)
                        self.assertEqual(class_id != "CLASS.NEU", fusion, errors)

    def test_nec_class_effects_only_for_nec_cards(self):
        for family, (suffix, field) in NEC_OWNERSHIP_CASES.items():
            card_id = f"RD15_C_NEC_{suffix}"
            ownership = f"CardDef/{card_id}.{field}: 'EFF.NEC.{suffix}'는 CLASS.NEC 카드만"
            self.assertFalse(any(ownership in e for e in self.errors_with_class(NEC, card_id, None, (MONSTERS_NEC,))), family)
            for class_id in NON_NEC_CARD_CLASSES:
                with self.subTest(family=family, class_id=class_id):
                    errors = self.errors_with_class(NEC, card_id, class_id, (MONSTERS_NEC,))
                    self.assertTrue(any(ownership in e for e in errors), errors)


if __name__ == "__main__":
    unittest.main()
