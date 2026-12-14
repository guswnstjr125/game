#!/usr/bin/env python3
"""IMP-040B (#197) ELE 몬스터·융합 staging 계약과 RD-18 §5·§6.3·§6.5·§16.2 (D1~D6, FIX-01~06) 회귀 테스트.

기대값은 RD-18 부록 §2·§6(ID·이름·유형·HP/ATK/DEF·레시피)과 RD-15 R3-A·R3-C(원소·도발·특성 조건·수치·한도)에서 가져온다.
거부 사례 표는 C# Imp040bEleMonsterFusionDataContractTests와 같다 (C#·Python 검증 결과 일치).
런타임 실행(추가 공격 부여, 순차 피해, 결과 강화, 원본 카드 한도 저장)은 검증하지 않는다 (RD-18 §6.5 책임).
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
from test_check_catalog_staging_nec import read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
MONSTERS = STAGING / "monsters-ele.xlsx"
CARDS = STAGING / "cards-ele.xlsx"
CLASSES = STAGING / "classes.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

M = "RD15_M_ELE_"
E = "EFF.MON.ELE."
BURN, WEAK = "STATUS_BURN", "STATUS_WEAK"
LIFE = "ShieldAbsorbAndExpire"

# D1 (FIX-01): RD-15 R3-C 일반 몬스터 15종의 고유 원소. 그 밖의 ELE 몬스터는 element를 생략한다.
ELEMENTS = {"NM01": "Fire", "NM02": "Wind", "NM03": "Earth", "NM04": "Earth", "NM05": "Fire", "NM06": "Water",
            "NM07": "Wind", "NM08": "Fire", "NM09": "Fire", "NM10": "Fire", "NM11": "Fire", "NM12": "Fire",
            "NM13": "Fire", "NM14": "Earth", "NM15": "Wind"}
# D2: 고유 방어형 도발
TAUNTS = {"NM14", "FS02", "FS05"}


def burn(amount, trig, scope, src=None, **extra):
    return dict(kind="ApplyStatus", amount=amount, triggerEvent=trig, targetScope=scope, sourceFilter=src, statusId=BURN, **extra)


def shield(amount, trig, scope, src=LIFE, **extra):
    return dict(kind="Shield", amount=amount, triggerEvent=trig, targetScope=scope, sourceFilter=src, **extra)


ROUND1_BURN = dict(limitScope="Round", limitCount=1, successRule="ActualBurnGainAtLeastOne")
# 기존 계약으로 표현하는 특성 19종 (CONTRACT-01 §10). 생략한 필드는 행에 없어야 한다.
EXISTING_EFFECTS = {
    "NM05": burn(1, "OnAttack", "DirectAttackTarget"),
    "NM06": shield(2, "OnSummon", "Self"),
    "NM07": dict(kind="ApplyStatus", amount=1, triggerEvent="OnSummon", targetScope="EnemyOne", statusId=WEAK),
    "NM08": burn(2, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **ROUND1_BURN),
    "NM09": burn(2, "OnDeath", "EarliestAppearedEnemy"),
    "NM10": burn(1, "OnSummon", "EnemyOne"),
    "NM11": shield(3, "OnSummon", "Self", "AnyEnemyHasBurn"),
    "NM12": shield(3, "OnSummon", "OtherAllyOne"),
    "NM13": burn(2, "OnSummon", "EnemyOne"),
    "NM15": shield(3, "FusionResultPlaced", "PlacedFusionResult", limitScope="Round", limitCount=1,
                   successRule="ActualShieldGainAtLeastOne"),
    "TP01.A": burn(3, "OnSummon", "AllEnemyMonsters"),
    "TP01.B": burn(2, "FusionResultPlaced", "AllEnemyMonsters", **ROUND1_BURN),
    "TP03.A": shield(5, "OnSummon", "Self"),
    "FS01.A": burn(3, "OnSummon", "EnemyOne"),
    "FS01.B": burn(1, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **ROUND1_BURN),
    "FS02": shield(5, "OnSummon", "Self"),
    "FS04": burn(2, "AfterDirectAttackReceived", "DirectAttacker", "SurvivingSelfAndAttacker", limitScope="Round",
                 limitCount=2, successRule="ActualBurnGainAtLeastOne"),
    "FS05": shield(3, "PlayerTurnStart", "Self", entityCombatLimit=3, successRule="ActualShieldGainAtLeastOne"),
    "FS06": shield(3, "OnSummon", "AllOtherAllyMonsters"),
}
# 신규 계약 특성 5종: D3 FS03, D5 TP02.A·B, D4 FS07 (F14), D6 TP03.B (F15)
NEW_SINGLE_EFFECTS = {
    "FS03": dict(kind="ExtraAttack", amount=1, triggerEvent="OnKill", targetScope="Self", sourceFilter="OwnDirectAttackDamage",
                 limitScope="Round", limitCount=1, successRule="ExtraAttackGranted"),
    "TP02.A": burn(3, "AfterDirectAttackReceived", "DirectAttacker", "SurvivingSelfAndAttacker", limitScope="Round",
                   limitCount=2, originalCardCombatLimit=3, successRule="ActualBurnGainAtLeastOne"),
    "TP02.B": shield(4, "PlayerTurnStart", "Self", originalCardCombatLimit=3, successRule="ActualShieldGainAtLeastOne"),
}
F14_FS07 = {
    "kind": "Composite", "triggerEvent": "OnSummon", "targetScope": "EnemyOne",
    "branches": [{"target": "MonsterSummonSequence", "when": {}, "steps": [
        {"op": "Damage", "to": "SelectedEnemy", "amount": 6, "mode": "SkillDamageFormula"},
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": BURN, "amount": 3, "after": "Survived"}]}],
}
F15_TP03B = {
    "kind": "Composite", "triggerEvent": "FusionResultPlaced", "targetScope": "PlacedFusionResult",
    "entityCombatLimit": 2, "successRule": "BundleTargetBuffed",
    "branches": [{"target": "FusionResultBundle", "when": {}, "limit": "OncePerEntity", "steps": [
        {"op": "MaxHpAdd", "to": "PlacedFusionResult", "amount": 3, "duration": "EntityOrBattleEnd"},
        {"op": "AllyAtkAdd", "to": "PlacedFusionResult", "amount": 2, "duration": "EntityOrBattleEnd"},
        {"op": "Shield", "to": "PlacedFusionResult", "amount": 5}]}],
}
EFFECT_FIELDS = ("kind", "amount", "triggerEvent", "targetScope", "sourceFilter", "statusId", "tokenId", "amountPerSacrifice",
                 "limitScope", "limitCount", "entityCombatLimit", "originalCardCombatLimit", "successRule", "branches")
EFFECT_ORDER = ["NM05", "NM06", "NM07", "NM08", "NM09", "NM10", "NM11", "NM12", "NM13", "NM15", "TP01.A", "TP01.B",
                "TP02.A", "TP02.B", "TP03.A", "TP03.B", "FS01.A", "FS01.B", "FS02", "FS03", "FS04", "FS05", "FS06", "FS07"]
# 몬스터 행의 직접 특성 (FIX-06: TP03은 TP03.A·TP03.B 복수 특성)
MONSTER_TRAITS = {
    "NM05": "NM05", "NM06": "NM06", "NM07": "NM07", "NM08": "NM08", "NM09": "NM09", "NM10": "NM10", "NM11": "NM11",
    "NM12": "NM12", "NM13": "NM13", "NM15": "NM15", "TP01": ["TP01.A", "TP01.B"], "TP02": ["TP02.A", "TP02.B"],
    "TP03": ["TP03.A", "TP03.B"], "FS01": ["FS01.A", "FS01.B"], "FS02": "FS02", "FS03": "FS03", "FS04": "FS04",
    "FS05": "FS05", "FS06": "FS06", "FS07": "FS07",
}
# IMP-039B FIX-04 FusionMaterialMonsterCard 적격 재료 12종
MATERIALS = {"NM01", "NM03", "NM04", "NM05", "NM06", "NM08", "NM09", "NM10", "NM11", "NM12", "NM13", "NM14"}


def appendix_ele_monsters() -> dict[str, dict]:
    rows, section = {}, ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if section.startswith("## 2.") and raw.startswith("| `" + M):
            cols = [c.strip() for c in raw.strip().strip("|").split("|")]
            rows[cols[0].strip("`")] = {"name": cols[1], "type": cols[3], "hp": int(cols[4]), "atk": int(cols[5]), "def": int(cols[6])}
    return rows


def appendix_ele_recipes() -> dict[str, tuple[str, str, str]]:
    recipes = {}
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("| `FUS.ELE."):
            cols = [c.strip() for c in raw.strip().strip("|").split("|")]
            a, b = [x.strip().strip("`") for x in cols[2].split("+")]
            recipes[cols[0].strip("`")] = (a, b, cols[3].split()[0].strip("`"))
    return recipes


def by_id(rows: list[dict]) -> dict[str, dict]:
    return {r["id"]: r for r in rows}


class EleMonsterDataTests(unittest.TestCase):
    """공식 자료 대조 (T01·T14)."""

    @classmethod
    def setUpClass(cls):
        cls.monsters = read_rows(MONSTERS)
        cls.cards = read_rows(CARDS)

    def test_workbook_tables_and_counts(self):
        self.assertEqual(list(self.monsters), ["AllyMonsterDef", "FusionRecipeDef", "EffectDef"])
        self.assertEqual({k: len(v) for k, v in self.monsters.items()},
                         {"AllyMonsterDef": 26, "FusionRecipeDef": 7, "EffectDef": 24})

    def test_monster_rows_match_appendix(self):
        official = appendix_ele_monsters()
        rows = by_id(self.monsters["AllyMonsterDef"])
        self.assertEqual(list(rows), list(official))
        types: dict[str, int] = {}
        for mid, spec in official.items():
            row = rows[mid]
            types[spec["type"]] = types.get(spec["type"], 0) + 1
            self.assertEqual(row["displayName"], spec["name"], mid)
            self.assertEqual((row["hp"], row["atk"], row["def"]), (spec["hp"], spec["atk"], spec["def"]), mid)
            self.assertEqual(row["classId"], "CLASS.ELE", mid)
            self.assertEqual(row["kind"], "Fusion" if spec["type"] == "융합 결과" else "Normal", mid)
        self.assertEqual(types, {"시작": 1, "일반": 15, "TOP": 3, "융합 결과": 7})

    def test_elements_and_taunts_match_rd15(self):
        rows = by_id(self.monsters["AllyMonsterDef"])
        self.assertEqual({mid[len(M):]: r["element"] for mid, r in rows.items() if "element" in r}, ELEMENTS)
        self.assertEqual({mid[len(M):] for mid, r in rows.items() if "taunt" in r}, TAUNTS)
        self.assertTrue(all(r["taunt"] == "Defensive" for r in rows.values() if "taunt" in r))

    def test_monster_trait_references(self):
        for mid, row in by_id(self.monsters["AllyMonsterDef"]).items():
            expected = MONSTER_TRAITS.get(mid[len(M):])
            if expected is None:
                self.assertFalse({"effectId", "effectIds"} & row.keys(), mid)
            elif isinstance(expected, list):
                self.assertNotIn("effectId", row, mid)
                self.assertEqual(row["effectIds"], [E + e for e in expected], mid)
            else:
                self.assertNotIn("effectIds", row, mid)
                self.assertEqual(row["effectId"], E + expected, mid)

    def test_effect_rows_match_contract(self):
        rows = by_id(self.monsters["EffectDef"])
        self.assertEqual(list(rows), [E + c for c in EFFECT_ORDER])
        expected = {**EXISTING_EFFECTS, **NEW_SINGLE_EFFECTS, "FS07": F14_FS07, "TP03.B": F15_TP03B}
        self.assertEqual((len(EXISTING_EFFECTS), len(expected) - len(EXISTING_EFFECTS)), (19, 5))
        for code, spec in expected.items():
            row = rows[E + code]
            self.assertTrue(row["displayName"].strip(), code)
            self.assertEqual(row.get("applicationMode"), None if spec["kind"] == "Composite" else "Grant", code)
            for field in EFFECT_FIELDS:
                self.assertEqual(row.get(field), spec.get(field), f"{code}.{field}")

    def test_recipes_match_appendix_and_never_use_results(self):
        rows = by_id(self.monsters["FusionRecipeDef"])
        monsters = by_id(self.monsters["AllyMonsterDef"])
        self.assertEqual({rid: (r["materialAId"], r["materialBId"], r["resultMonsterId"]) for rid, r in rows.items()},
                         appendix_ele_recipes())
        materials = set()
        for rid, r in rows.items():
            self.assertEqual(r["kind"], "Recipe", rid)
            self.assertNotEqual(r["materialAId"], r["materialBId"], rid)
            self.assertEqual(monsters[r["resultMonsterId"]]["kind"], "Fusion", rid)
            materials |= {r["materialAId"], r["materialBId"]}
        self.assertTrue(all(monsters[m]["kind"] == "Normal" for m in materials))
        self.assertEqual({m[len(M):] for m in materials}, MATERIALS)
        self.assertFalse(materials & {r["resultMonsterId"] for r in rows.values()})

    def test_fix04_material_cards_and_f10_recipe_ids_resolve(self):
        recipes = set(by_id(self.monsters["FusionRecipeDef"]))
        cards = [c for c in self.cards["CardDef"] if c["kind"] == "Monster" and c["monsterId"][len(M):] in MATERIALS]
        self.assertEqual(len(cards), 12)
        fused = {rid for e in self.cards["EffectDef"] if e.get("kind") == "Composite"
                 for b in e["branches"] for s in b["steps"] for rid in s.get("recipeIds", [])}
        self.assertEqual(fused, recipes)

    def test_element_transform_forms_match_start_skill(self):
        classes = read_rows(CLASSES)
        cards = by_id(self.cards["CardDef"])
        monsters = by_id(self.monsters["AllyMonsterDef"])
        checked = 0
        for effect in classes["EffectDef"]:
            for branch in effect.get("branches") or []:
                when = branch.get("when", {})
                for step in branch.get("steps", []):
                    if step.get("op") == "TransformElement" and step["formCardId"].startswith("RD15_C_ELE_"):
                        self.assertEqual(monsters[cards[step["formCardId"]]["monsterId"]]["element"], when["element"])
                        checked += 1
        self.assertEqual(checked, 4)


class EleMonsterStagingTests(unittest.TestCase):
    """staging 단독·결합 검증과 PendingExternal (T04·T07)."""

    def test_monsters_alone_tracks_class_and_status_only(self):
        report = staging.validate_workbooks([MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        grouped: dict[tuple, int] = {}
        for item in report["pending_external_references"]:
            key = (re.sub(r"\[\d+\]", "[]", item["field"]), item["owner_domain"])
            grouped[key] = grouped.get(key, 0) + 1
        self.assertEqual(grouped, {("classId", "classes.xlsx"): 26, ("statusId", "statuses-buffs.xlsx"): 12,
                                   ("branches[].steps[].statusId", "statuses-buffs.xlsx"): 1})

    def test_cards_with_monsters_resolve_imp039b_references(self):
        report = staging.validate_workbooks([CARDS, MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        self.assertFalse(any(p["owner_domain"] == "monsters-ele.xlsx" for p in report["pending_external_references"]))

    def test_full_staging_pending_formula(self):
        report = staging.validate_workbooks(sorted(STAGING.glob("*.xlsx")))
        self.assertTrue(report["ok"], report["errors"])
        pending = report["pending_external_references"]
        # 기존 pending 46 − 해소 42 (monsterId 25 + recipeIds 16 + classes 시작 몬스터 1) + 신규 공식 외부 참조 0 = 4
        self.assertEqual(len(pending), 46 - 42 + 0)
        self.assertEqual(sorted(p["owner_domain"] for p in pending),
                         ["cards-common.xlsx", "monsters-bea.xlsx", "monsters-bea.xlsx", "monsters-hol.xlsx"])
        self.assertEqual(report["table_counts"]["FusionRecipeDef"], 7)


class EleMonsterMutationTests(unittest.TestCase):
    """잘못된 데이터 거부. 각 사례는 오류 위치 조각을 기대한다 (C# Imp040b 테스트와 같은 표)."""

    @classmethod
    def setUpClass(cls):
        cls.base = {"monsters-ele.xlsx": read_rows(MONSTERS), "cards-ele.xlsx": read_rows(CARDS), "classes.xlsx": read_rows(CLASSES)}

    def errors_for(self, edit):
        tables = copy.deepcopy(self.base)
        m = tables["monsters-ele.xlsx"]
        edit(by_id(m["AllyMonsterDef"]), by_id(m["EffectDef"]), by_id(m["FusionRecipeDef"]), tables)
        with tempfile.TemporaryDirectory() as tmp:
            paths = [write_tables(pathlib.Path(tmp) / name, t) for name, t in tables.items()]
            report = staging.validate_workbooks(paths)
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, fragment, edit):
        errors = self.errors_for(edit)
        self.assertTrue(any(fragment in e for e in errors), (fragment, errors))

    def test_unmodified_baseline_is_valid(self):
        with tempfile.TemporaryDirectory() as tmp:
            paths = [write_tables(pathlib.Path(tmp) / n, t) for n, t in copy.deepcopy(self.base).items()]
            report = staging.validate_workbooks(paths)
        self.assertTrue(report["ok"], report["errors"])

    # --- D1 element (FIX-01) ---
    def test_d1_element_rejections(self):
        self.assert_rejects(M + "NM01.element", lambda m, e, r, t: m[M + "NM01"].update(element="Fire2"))
        self.assert_rejects(M + "NM01.element", lambda m, e, r, t: m[M + "NM01"].update(element="None"))
        self.assert_rejects(M + "NM01.element", lambda m, e, r, t: m[M + "NM01"].pop("element"))
        self.assert_rejects(M + "NM02.element", lambda m, e, r, t: m[M + "NM02"].update(element="Fire"))
        self.assert_rejects(M + "FS01.element", lambda m, e, r, t: m[M + "FS01"].update(element="Fire"))
        self.assert_rejects(M + "TP01.element", lambda m, e, r, t: m[M + "TP01"].update(element="Fire"))
        self.assert_rejects(M + "SM01.element", lambda m, e, r, t: m[M + "SM01"].update(element="Fire"))
        self.assert_rejects(M + "NM01.element", lambda m, e, r, t: m[M + "NM01"].update(kind="Token"))

    def test_d1_element_transform_form_mismatch(self):
        # 변환 형태(NM06 하급 물의 정령)의 원소가 시작 스킬 when.element와 다르면 거부한다.
        errors = self.errors_for(lambda m, e, r, t: m[M + "NM06"].update(element="Fire"))
        self.assertTrue(any(f"{M}NM06.element" in x and "Water" in x for x in errors), errors)

    # --- D2 taunt ---
    def test_d2_taunt_rejections(self):
        self.assert_rejects(M + "NM14.taunt", lambda m, e, r, t: m[M + "NM14"].update(taunt="Offensive"))
        self.assert_rejects(M + "NM14.taunt", lambda m, e, r, t: m[M + "NM14"].update(taunt=True))
        self.assert_rejects(M + "NM14.taunt", lambda m, e, r, t: m[M + "NM14"].pop("taunt"))
        self.assert_rejects(M + "NM01.taunt", lambda m, e, r, t: m[M + "NM01"].update(taunt="Defensive"))

    # --- D3 ExtraAttack (FIX-02) ---
    def test_d3_extra_attack_rejections(self):
        fs03 = E + "FS03"
        self.assert_rejects(fs03 + ".triggerEvent", lambda m, e, r, t: e[fs03].update(triggerEvent="OnAttack"))
        self.assert_rejects(fs03 + ".sourceFilter", lambda m, e, r, t: e[fs03].pop("sourceFilter"))
        self.assert_rejects(fs03 + ".targetScope", lambda m, e, r, t: e[fs03].update(targetScope="AllyOne"))
        self.assert_rejects(fs03 + ".amount", lambda m, e, r, t: e[fs03].update(amount=0))
        self.assert_rejects(fs03 + ".limitCount", lambda m, e, r, t: e[fs03].update(limitCount=2))
        self.assert_rejects(fs03 + ".limitScope", lambda m, e, r, t: e[fs03].update(limitScope="Combat"))
        self.assert_rejects(fs03 + ".successRule", lambda m, e, r, t: e[fs03].update(successRule="X"))
        self.assert_rejects(fs03 + ".statusId", lambda m, e, r, t: e[fs03].update(statusId=BURN))

    # --- D4 F14 (FIX-03) ---
    def test_d4_f14_rejections(self):
        fs07 = E + "FS07"

        def steps(e):
            return e[fs07]["branches"][0]["steps"]
        self.assert_rejects(fs07 + ".branches[0].steps", lambda m, e, r, t: steps(e).append({"op": "Shield", "to": "SelectedEnemy", "amount": 1}))
        self.assert_rejects(fs07 + ".branches[0].steps", lambda m, e, r, t: steps(e).reverse())
        self.assert_rejects(fs07 + ".branches[0].steps", lambda m, e, r, t: steps(e)[1].update(to="RemainingEnemyMonsters"))
        self.assert_rejects(fs07 + ".branches[0].steps[1].after", lambda m, e, r, t: steps(e)[1].update(after="Killed"))
        self.assert_rejects(fs07 + ".branches[0].steps[0]", lambda m, e, r, t: steps(e)[0].update(after="Survived"))
        self.assert_rejects(fs07 + ".branches[0].steps[0].mode", lambda m, e, r, t: steps(e)[0].update(mode="FixedShieldable"))
        self.assert_rejects(fs07 + ".branches[0].steps[0].amount", lambda m, e, r, t: steps(e)[0].update(amount=5))
        self.assert_rejects(fs07 + ".branches[0].steps[1].amount", lambda m, e, r, t: steps(e)[1].update(amount=2))
        self.assert_rejects(fs07 + ".branches[0].when", lambda m, e, r, t: e[fs07]["branches"][0].update(when={"precondition": "LivingAllyFusionResult"}))
        self.assert_rejects(fs07 + ".limitScope", lambda m, e, r, t: e[fs07].update(limitScope="Round", limitCount=1))
        self.assert_rejects(fs07 + ".triggerEvent", lambda m, e, r, t: e[fs07].pop("triggerEvent"))
        self.assert_rejects(fs07 + ".targetScope", lambda m, e, r, t: e[fs07].update(targetScope="AllEnemyMonsters"))
        self.assert_rejects(fs07 + ".branches", lambda m, e, r, t: e[fs07]["branches"].append(copy.deepcopy(e[fs07]["branches"][0])))

    # --- D5 originalCardCombatLimit ---
    def test_d5_original_card_limit_rejections(self):
        a, b = E + "TP02.A", E + "TP02.B"
        self.assert_rejects(a + ".originalCardCombatLimit", lambda m, e, r, t: e[a].update(entityCombatLimit=3))
        self.assert_rejects(a + ".originalCardCombatLimit", lambda m, e, r, t: e[a].update(originalCardCombatLimit=0))
        self.assert_rejects(a + ".originalCardCombatLimit", lambda m, e, r, t: e[a].update(originalCardCombatLimit="3"))
        self.assert_rejects(a + ".originalCardCombatLimit", lambda m, e, r, t: e[a].update(originalCardCombatLimit=2))
        self.assert_rejects(a + ".limitScope", lambda m, e, r, t: e[a].update(limitScope="Combat"))
        self.assert_rejects(b + ".successRule", lambda m, e, r, t: e[b].pop("successRule"))
        self.assert_rejects(b + ".originalCardCombatLimit", lambda m, e, r, t: e[b].pop("originalCardCombatLimit"))

        def on_fusion(m, e, r, t):
            m[M + "TP02"].pop("effectIds")
            m[M + "TP02"]["effectId"] = a
            m[M + "FS02"]["effectId"] = b
            m[M + "TP03"]["effectIds"] = [E + "TP03.A", E + "TP03.B", E + "FS02"]
        self.assert_rejects(M + "FS02.effectId", on_fusion)

    # --- D6 F15 (FIX-04) ---
    def test_d6_f15_rejections(self):
        tp = E + "TP03.B"

        def steps(e):
            return e[tp]["branches"][0]["steps"]
        self.assert_rejects(tp + ".branches[0].steps", lambda m, e, r, t: steps(e).reverse())
        self.assert_rejects(tp + ".branches[0].steps", lambda m, e, r, t: steps(e).pop())
        self.assert_rejects(tp + ".branches[0].steps[0].duration", lambda m, e, r, t: steps(e)[0].update(duration="RoundEnd"))
        self.assert_rejects(tp + ".branches[0].steps[2]", lambda m, e, r, t: steps(e)[2].update(to="Self"))
        self.assert_rejects(tp + ".branches[0].limit", lambda m, e, r, t: e[tp]["branches"][0].pop("limit"))
        self.assert_rejects(tp + ".branches[0].steps[2].amount", lambda m, e, r, t: steps(e)[2].update(amount=4))
        self.assert_rejects(tp + ".originalCardCombatLimit", lambda m, e, r, t: e[tp].update(originalCardCombatLimit=2))
        self.assert_rejects(tp + ".successRule", lambda m, e, r, t: e[tp].update(successRule="ActualShieldGainAtLeastOne"))
        self.assert_rejects(tp + ".entityCombatLimit", lambda m, e, r, t: e[tp].pop("entityCombatLimit"))
        self.assert_rejects(tp + ".triggerEvent", lambda m, e, r, t: e[tp].update(triggerEvent="OnSummon"))

    # --- FIX-05 몬스터 전용 효과 참조 제한 ---
    def test_fix05_monster_only_effects_reject_card_references(self):
        for code in ("FS03", "FS07", "TP03.B", "TP02.B"):
            def edit(m, e, r, t, code=code):
                card = by_id(t["cards-ele.xlsx"]["CardDef"])["RD15_C_ELE_SK01"]
                card["effectId"] = E + code
            self.assert_rejects("RD15_C_ELE_SK01.effectId", edit)

    def test_fix05_monster_only_effects_reject_sacrifice_follow_up(self):
        def edit(m, e, r, t):
            card = by_id(t["cards-ele.xlsx"]["CardDef"])["RD15_C_ELE_NM01"]
            card.update(effectIds=["Sacrifice", E + "FS03"], sacrificeMin=0, sacrificeMax=1)
        self.assert_rejects("RD15_C_ELE_NM01.effectIds[1]", edit)

    def test_fix05_monster_family_must_not_bypass_skill_family(self):
        # F11 형태(스킬 전용)를 몬스터가 참조하는 우회와 F14 대상 이름을 바꾼 우회를 모두 거부한다.
        fs07 = E + "FS07"
        self.assert_rejects(fs07, lambda m, e, r, t: e[fs07]["branches"][0].update(target="PreSelectedSequence"))

    # --- 융합 레시피 (§16.2) ---
    def test_recipe_rejections(self):
        self.assert_rejects("FUS.ELE.01.materialAId", lambda m, e, r, t: r["FUS.ELE.01"].update(materialAId=M + "FS02"))
        self.assert_rejects("FUS.ELE.01.materialBId", lambda m, e, r, t: r["FUS.ELE.01"].update(materialBId=M + "NM10"))
        self.assert_rejects("FUS.ELE.01.resultMonsterId", lambda m, e, r, t: r["FUS.ELE.01"].update(resultMonsterId=M + "NM01"))
        self.assert_rejects("FUS.ELE.01.materialAId", lambda m, e, r, t: r["FUS.ELE.01"].update(materialAId=M + "NM99"))
        self.assert_rejects("FUS.ELE.01.resultMonsterId", lambda m, e, r, t: r["FUS.ELE.01"].pop("resultMonsterId"))
        self.assert_rejects("FUS.ELE.01", lambda m, e, r, t: t["monsters-ele.xlsx"]["FusionRecipeDef"].append(dict(r["FUS.ELE.01"])))


class EleMonsterOnlyRelicNodeSourceTests(unittest.TestCase):
    """FIX-05 (PM-FIX-01): 유물(RelicDef.effectId)·노드 버프(NodeBuffDef.effectId)가 몬스터 특성 전용 효과를 참조하면
    참조 위치 제한으로 거부한다. 전체 staging 디렉터리를 기준으로 한 행의 effectId만 바꾼다 (C# 같은 표)."""

    MONSTER_ONLY = ("FS03", "FS07", "TP03.B", "TP02.B")  # ExtraAttack, F14, F15, originalCardCombatLimit
    SOURCES = (("relics.xlsx", "RelicDef", "RD17-N01"), ("statuses-buffs.xlsx", "NodeBuffDef", "NB.ALLY_ATK"))

    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def report_for(self, edit=None):
        tables = copy.deepcopy(self.base)
        if edit:
            edit(tables)
        with tempfile.TemporaryDirectory() as tmp:
            return staging.validate_workbooks([write_tables(pathlib.Path(tmp) / n, t) for n, t in tables.items()])

    def test_monster_only_effects_rejected_from_relics_and_nodes(self):
        for file, table, rec_id in self.SOURCES:
            for code in self.MONSTER_ONLY:
                with self.subTest(table=table, effect=code):
                    def edit(t, file=file, table=table, rec_id=rec_id, code=code):
                        by_id(t[file][table])[rec_id]["effectId"] = E + code
                    errors = self.report_for(edit)["errors"]
                    expected = f"{file}/{table}/{rec_id}.effectId: 몬스터 특성 전용 효과 '{E + code}'"
                    self.assertTrue(any(e.startswith(expected) for e in errors), (expected, errors))

    def test_existing_relic_node_and_same_class_monster_references_accepted(self):
        report = self.report_for()
        self.assertTrue(report["ok"], report["errors"])
        self.assertFalse([e for e in report["errors"] if "몬스터 특성 전용" in e])


if __name__ == "__main__":
    unittest.main()
