#!/usr/bin/env python3
"""IMP-040A (#196) NEC 몬스터·토큰 staging 계약과 RD-18 §6.3 몬스터 특성 데이터 계약 회귀 테스트.

기대값은 RD-18 부록 §2(ID·이름·유형·HP/ATK/DEF)와 RD-15 R3-B(특성 조건·수치·한도)에서 가져온다.
거부 사례 표는 C# Imp040aNecMonsterDataContractTests와 같다 (C#·Python 검증 결과 일치).
런타임 실행은 검증하지 않는다 (RD-18 §6.3 책임).
"""
from __future__ import annotations

import copy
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
from test_check_catalog_staging_nec import read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
MONSTERS = STAGING / "monsters-nec.xlsx"
NEC = STAGING / "cards-nec.xlsx"
CLASSES = STAGING / "classes.xlsx"
RELICS = STAGING / "relics.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

M = "RD15_M_NEC_"
E = "EFF.MON.NEC."
POISON = "STATUS_POISON"
SHIELD_LIFE = "ShieldAbsorbAndExpire"

# RD-15 R3-B 특성 → EffectDef (RD-18 §6.3 표). 생략한 필드는 행에 없어야 한다.
EXPECTED_EFFECTS = {
    "NM05": dict(kind="ApplyStatus", amount=1, triggerEvent="OnSummon", targetScope="EnemyOne", statusId=POISON),
    "NM06": dict(kind="ApplyStatus", amount=1, triggerEvent="AfterDirectAttack", targetScope="DirectAttackTarget",
                 sourceFilter="SurvivingTargetOnly", statusId=POISON, limitScope="Round", limitCount=1,
                 successRule="ActualPoisonGainAtLeastOne"),
    "NM07": dict(kind="ApplyStatus", amount=1, triggerEvent="AfterDirectAttack", targetScope="DirectAttackTarget",
                 sourceFilter="SurvivingTargetOnly", statusId=POISON, limitScope="Round", limitCount=1,
                 successRule="ActualPoisonGainAtLeastOne"),
    "NM08": dict(kind="CreateToken", amount=1, triggerEvent="OnDeath", targetScope="FirstEmptyAllySlot",
                 tokenId=M + "TK02"),
    "NM09": dict(kind="Shield", amount=2, triggerEvent="AfterOtherAllyDied", targetScope="Self",
                 sourceFilter=SHIELD_LIFE, limitScope="Round", limitCount=1, successRule="ActualShieldGainAtLeastOne"),
    "NM10": dict(kind="CreateToken", amount=1, triggerEvent="OnDeath", targetScope="FirstEmptyAllySlot",
                 tokenId=M + "TK01"),
    "NM11": dict(kind="AllyAtkAdd", amount=1, triggerEvent="OtherAllyDied", targetScope="Self",
                 limitScope="Round", limitCount=1, entityCombatLimit=3, successRule="ActualAtkGainAtLeastOne"),
    "NM12": dict(kind="Draw", amount=2, triggerEvent="SacrificeSucceeded", targetScope="PlayerHand"),
    "NM13": dict(kind="Shield", amount=4, triggerEvent="SacrificeSucceeded", targetScope="SummonedMonster",
                 sourceFilter=SHIELD_LIFE),
    "NM14": dict(kind="CreateToken", amount=1, triggerEvent="OnSummon", targetScope="FirstEmptyAllySlot",
                 tokenId=M + "TK01"),
    "NM15": dict(kind="AllyAtkAdd", amount=1, triggerEvent="OtherAllyDied", targetScope="Self", sourceFilter="TokenOnly",
                 limitScope="Round", limitCount=1, entityCombatLimit=3, successRule="ActualAtkGainAtLeastOne"),
    "TK03": dict(kind="ApplyStatus", amount=1, triggerEvent="AfterDirectAttack", targetScope="DirectAttackTarget",
                 sourceFilter="SurvivingTargetOnly", statusId=POISON, limitScope="Round", limitCount=1,
                 successRule="ActualPoisonGainAtLeastOne"),
    "TP01.A": dict(kind="ApplyStatus", amount=1, triggerEvent="OnSummon", targetScope="AllEnemyMonsters", statusId=POISON),  # IMP-109: 2 -> 1
    "TP01.B": dict(kind="ApplyStatus", amount=1, triggerEvent="OtherAllySacrificed", targetScope="AllEnemyMonsters",
                   statusId=POISON, limitScope="Round", limitCount=1, successRule="ActualPoisonGainAtLeastOne"),
    "TP02.A": dict(kind="CreateToken", amount=2, triggerEvent="OnSummon", targetScope="EmptyAllySlots",
                   tokenId=M + "TK01"),
    "TP02.B": dict(kind="CreateToken", amount=1, triggerEvent="PlayerTurnStart", targetScope="FirstEmptyAllySlot",
                   tokenId=M + "TK01", entityCombatLimit=2, successRule="TokenCreated"),
    "TP03.A": dict(kind="Damage", amountPerSacrifice=4, triggerEvent="SacrificeSucceeded", targetScope="PreselectedEnemy",
                   sourceFilter="FixedShieldable"),
    "TP03.B": dict(kind="AllyAtkAdd", amount=2, triggerEvent="OtherAllySacrificed", targetScope="Self",
                   entityCombatLimit=2, successRule="ActualAtkGainAtLeastOne"),
}
EFFECT_FIELDS = ("kind", "amount", "amountPerSacrifice", "triggerEvent", "targetScope", "sourceFilter", "statusId",
                 "tokenId", "limitScope", "limitCount", "entityCombatLimit", "successRule")

# 몬스터 행의 직접 특성 (없으면 두 필드 모두 생략)
MONSTER_EFFECTS = {
    "NM05": "NM05", "NM06": "NM06", "NM07": "NM07", "NM08": "NM08", "NM09": "NM09", "NM10": "NM10",
    "NM11": "NM11", "NM14": "NM14", "NM15": "NM15", "TK03": "TK03",
    "TP01": ["TP01.A", "TP01.B"], "TP02": ["TP02.A", "TP02.B"], "TP03": "TP03.B",
}
# 소환 카드의 희생 특성 (P-2): effectIds 후속, sacrificeMin, sacrificeMax
CARD_SACRIFICE = {"NM12": ("NM12", 0, 1), "NM13": ("NM13", 0, 1), "TP03": ("TP03.A", 0, 2)}
TRAITLESS = {"SM01", "NM01", "NM02", "NM03", "NM04", "TK01", "TK02"}
# RD-15 R3-B 공식 특성 수
OFFICIAL_TRAIT_COUNTS = {code: 1 for code in ("NM05", "NM06", "NM07", "NM08", "NM09", "NM10", "NM11", "NM12",
                                              "NM13", "NM14", "NM15", "TK03")}
OFFICIAL_TRAIT_COUNTS.update({"TP01": 2, "TP02": 2, "TP03": 2})


def appendix_nec_monsters() -> dict[str, dict]:
    """RD-18 부록 §2의 NEC 행 (정식 ID, 이름, 유형, HP, ATK, DEF, 카드)."""
    rows = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 2.") or not raw.startswith("| `RD15_M_NEC_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        rows[cols[0].strip("`")] = {"name": cols[1], "type": cols[3], "hp": int(cols[4]), "atk": int(cols[5]),
                                    "def": int(cols[6]), "card": cols[7].strip("`")}
    return rows


def by_id(rows: list[dict]) -> dict[str, dict]:
    return {r["id"]: r for r in rows}


class NecMonsterDataTests(unittest.TestCase):
    """공식 자료 대조 (T01·T14)."""

    @classmethod
    def setUpClass(cls):
        cls.monsters = read_rows(MONSTERS)
        cls.cards = read_rows(NEC)

    def test_workbook_owns_only_monster_tables(self):
        self.assertEqual(set(self.monsters), {"AllyMonsterDef", "EffectDef"})
        self.assertEqual(len(self.monsters["AllyMonsterDef"]), 22)
        self.assertEqual(len(self.monsters["EffectDef"]), 18)

    def test_monster_rows_match_appendix(self):
        official = appendix_nec_monsters()
        self.assertEqual(len(official), 22)
        rows = by_id(self.monsters["AllyMonsterDef"])
        self.assertEqual(list(rows), list(official))
        kinds = {"시작": 0, "일반": 0, "TOP": 0, "토큰": 0}
        for mid, spec in official.items():
            row = rows[mid]
            kinds[spec["type"]] += 1
            self.assertEqual(row["displayName"], spec["name"], mid)
            self.assertEqual((row["hp"], row["atk"], row["def"]), (spec["hp"], spec["atk"], spec["def"]), mid)
            self.assertEqual(row["classId"], "CLASS.NEC", mid)
            self.assertEqual(row["kind"], "Token" if spec["type"] == "토큰" else "Normal", mid)
        self.assertEqual(kinds, {"시작": 1, "일반": 15, "TOP": 3, "토큰": 3})

    def test_monster_trait_references(self):
        rows = by_id(self.monsters["AllyMonsterDef"])
        for mid, row in rows.items():
            code = mid[len(M):]
            expected = MONSTER_EFFECTS.get(code)
            if expected is None:
                self.assertNotIn("effectId", row, mid)
                self.assertNotIn("effectIds", row, mid)
            elif isinstance(expected, list):
                self.assertNotIn("effectId", row, mid)
                self.assertEqual(row["effectIds"], [E + e for e in expected], mid)
            else:
                self.assertNotIn("effectIds", row, mid)
                self.assertEqual(row["effectId"], E + expected, mid)

    def test_effect_rows_match_rd15(self):
        rows = by_id(self.monsters["EffectDef"])
        self.assertEqual(list(rows), [E + code for code in EXPECTED_EFFECTS])
        for code, spec in EXPECTED_EFFECTS.items():
            row = rows[E + code]
            self.assertEqual(row.get("applicationMode"), "Grant", code)
            self.assertTrue(row["displayName"].strip(), code)
            for field in EFFECT_FIELDS:
                self.assertEqual(row.get(field), spec.get(field), f"{code}.{field}")
            self.assertNotIn("branches", row, code)

    def test_only_three_card_rows_gain_sacrifice_traits(self):
        cards = by_id(self.cards["CardDef"])
        self.assertEqual(len(cards), 34)
        for cid, row in cards.items():
            code = cid[len("RD15_C_NEC_"):]
            if code in CARD_SACRIFICE:
                follow, lo, hi = CARD_SACRIFICE[code]
                self.assertEqual(row["kind"], "Monster")
                self.assertEqual(row["monsterId"], M + code)
                self.assertEqual(row["effectIds"], ["Sacrifice", E + follow], cid)
                self.assertEqual((row["sacrificeMin"], row["sacrificeMax"]), (lo, hi), cid)
                self.assertNotIn("effectId", row, cid)
            else:
                self.assertNotIn("sacrificeMin", row, cid)
                self.assertNotIn("sacrificeMax", row, cid)
                if row["kind"] == "Monster":
                    self.assertEqual(set(row) - {"exhaust"}, {"id", "displayName", "kind", "classId", "cost", "monsterId"}, cid)

    def test_trait_possession_matches_official_counts(self):
        sources = staging.monster_trait_sources(by_id(self.cards["CardDef"]), by_id(self.monsters["AllyMonsterDef"]))
        counts = {mid[len(M):]: len(found) for mid, found in sources.items() if found}
        self.assertEqual(counts, OFFICIAL_TRAIT_COUNTS)
        self.assertEqual(sum(counts.values()), 18)
        self.assertTrue(TRAITLESS.isdisjoint(counts))
        self.assertEqual(sources[M + "NM12"], [("CardDef", "RD15_C_NEC_NM12", "effectIds[1]", E + "NM12")])
        self.assertEqual(sources[M + "TP03"], [("AllyMonsterDef", M + "TP03", "effectId", E + "TP03.B"),
                                               ("CardDef", "RD15_C_NEC_TP03", "effectIds[1]", E + "TP03.A")])
        referenced = sorted(eid for found in sources.values() for *_, eid in found)
        self.assertEqual(referenced, sorted(E + code for code in EXPECTED_EFFECTS))

    def test_sacrifice_handler_alone_is_not_a_trait(self):
        cards = by_id(copy.deepcopy(self.cards["CardDef"]))
        cards["RD15_C_NEC_NM01"].update(effectIds=["Sacrifice", "EFF.NEC.GK05"], sacrificeMin=0, sacrificeMax=1)
        cards["RD15_C_NEC_NM02"].update(effectIds=["Sacrifice", E + "NM12"])
        sources = staging.monster_trait_sources(cards, by_id(self.monsters["AllyMonsterDef"]))
        self.assertEqual(sources[M + "NM01"], [])
        self.assertEqual(sources[M + "NM02"], [])

    def test_tp03_damage_and_atk_stay_within_gimmick_caps(self):
        effects = by_id(self.monsters["EffectDef"])
        card = by_id(self.cards["CardDef"])["RD15_C_NEC_TP03"]
        per = effects[E + "TP03.A"]["amountPerSacrifice"]
        damage = [per * n for n in range(card["sacrificeMin"], card["sacrificeMax"] + 1)]
        self.assertEqual(damage, [0, 4, 8])
        self.assertLessEqual(max(damage), 8)
        tp03 = by_id(self.monsters["AllyMonsterDef"])[M + "TP03"]
        growth = effects[E + "TP03.B"]
        self.assertEqual(tp03["atk"] + growth["amount"] * growth["entityCombatLimit"], 10)

    def test_tokens_have_no_card_and_resolve_card_references(self):
        tokens = {mid for mid, row in by_id(self.monsters["AllyMonsterDef"]).items() if row["kind"] == "Token"}
        self.assertEqual(tokens, {M + "TK01", M + "TK02", M + "TK03"})
        cards = self.cards["CardDef"]
        self.assertFalse(tokens & {c.get("monsterId") for c in cards})
        pooled = {e for p in self.cards["PoolDef"] for e in p["entries"]}
        self.assertFalse(tokens & pooled)
        report = staging.validate_workbooks([NEC, MONSTERS])
        self.assertFalse(any(p["target_id"] in tokens for p in report["pending_external_references"]))


class NecMonsterStagingTests(unittest.TestCase):
    """staging 단독·결합 검증과 교차 도메인 참조 (PM-CHECK-01)."""

    def test_monsters_alone_tracks_class_and_status_only(self):
        report = staging.validate_workbooks([MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        grouped: dict[tuple, int] = {}
        for item in report["pending_external_references"]:
            key = (re.sub(r"\[\d+\]", "[]", item["field"]), item["owner_domain"])
            grouped[key] = grouped.get(key, 0) + 1
        self.assertEqual(grouped, {("classId", "classes.xlsx"): 22, ("statusId", "statuses-buffs.xlsx"): 6})
        self.assertEqual(report["table_counts"], {"AllyMonsterDef": 22, "EffectDef": 18})

    def test_cards_alone_rejects_unregistered_monster_effects(self):
        report = staging.validate_workbooks([NEC])
        self.assertFalse(report["ok"])
        self.assertEqual(sorted(report["errors"]), sorted(
            f"cards-nec.xlsx/CardDef/RD15_C_NEC_{c}.effectIds[1]: 미등록 참조 '{E}{f}'(Effect)."
            for c, f in (("NM12", "NM12"), ("NM13", "NM13"), ("TP03", "TP03.A"))))

    def test_cards_with_monsters_resolve_internally(self):
        report = staging.validate_workbooks([NEC, MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        owners = {p["owner_domain"] for p in report["pending_external_references"]}
        self.assertNotIn("monsters-nec.xlsx", owners)
        self.assertEqual(len(report["pending_external_references"]), 63 - 23 + 22 + 6)

    def test_full_staging_directory_is_valid(self):
        report = staging.validate_workbooks(sorted(STAGING.glob("*.xlsx")))
        self.assertTrue(report["ok"], report["errors"])
        self.assertEqual(report["table_counts"]["AllyMonsterDef"], 22 + 26 + 26 + 19 + 7)  # NEC 22 + ELE 26 (IMP-040B) + BEA 26 (IMP-040C) + HOL 19 (IMP-040D) + COM 7 (IMP-040E)
        owners = {p["owner_domain"] for p in report["pending_external_references"]}
        self.assertFalse(owners & {"monsters-nec.xlsx", "classes.xlsx", "cards-nec.xlsx", "relics.xlsx"})

    def test_exporter_keeps_monster_effect_ids_as_array_and_still_rejects_relic(self):
        book = openpyxl.load_workbook(MONSTERS, read_only=True)
        try:
            rows, _ = exporter.catalog_rows(book["AllyMonsterDef"], "monsters-nec.xlsx/AllyMonsterDef")
        finally:
            book.close()
        tp01 = by_id(rows)[M + "TP01"]
        self.assertEqual(tp01["effectIds"], [E + "TP01.A", E + "TP01.B"])
        with tempfile.TemporaryDirectory() as tmp:
            path = write_tables(pathlib.Path(tmp) / "relics.xlsx",
                                {"RelicDef": [{"id": "RD17-N01", "displayName": "x", "kind": "Normal",
                                               "effectIds": ["EFF.RELIC.N01", "EFF.RELIC.N02"]}]})
            report = staging.validate_workbooks([path])
        self.assertTrue(any("CardDef 전용" in e for e in report["errors"]), report["errors"])


class NecMonsterMutationTests(unittest.TestCase):
    """잘못된 데이터 거부. 각 사례는 오류 위치 조각을 기대한다 (C# Imp040a 테스트와 같은 표)."""

    def setUp(self):
        self.monsters = read_rows(MONSTERS)
        self.cards = read_rows(NEC)
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def errors_for(self, monsters=None, cards=None):
        mt, ct = copy.deepcopy(self.monsters), copy.deepcopy(self.cards)
        if monsters:
            monsters(by_id(mt["AllyMonsterDef"]), by_id(mt["EffectDef"]), mt)
        if cards:
            cards(by_id(ct["CardDef"]))
        tmp = pathlib.Path(self.tmp.name)
        report = staging.validate_workbooks([write_tables(tmp / "monsters-nec.xlsx", mt),
                                             write_tables(tmp / "cards-nec.xlsx", ct)])
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, fragment, monsters=None, cards=None):
        errors = self.errors_for(monsters, cards)
        self.assertTrue(any(fragment in e for e in errors), errors)

    # --- PM-CHECK-04: 아군 Heal 권한은 한 번만 진단한다 (C# Imp040a 테스트와 같은 사례) ---
    @staticmethod
    def add_heal(effects, table):
        table["EffectDef"].append({"id": E + "X01", "displayName": "회복", "kind": "Heal", "amount": 2})

    def test_nec_single_heal_rejected_once(self):
        def edit(m, e, t):
            self.add_heal(e, t)
            m[M + "NM01"]["effectId"] = E + "X01"
        errors = [x for x in self.errors_for(monsters=edit) if f"/{M}NM01." in x]
        self.assertEqual(len(errors), 1, errors)
        self.assertIn(f"{M}NM01.effectId:", errors[0])
        self.assertIn("CombatHeal", errors[0])

    def test_nec_multi_trait_heal_rejected_once(self):
        def edit(m, e, t):
            self.add_heal(e, t)
            m[M + "TP01"]["effectIds"] = [E + "TP01.A", E + "TP01.B", E + "X01"]
        errors = [x for x in self.errors_for(monsters=edit) if f"/{M}TP01." in x]
        self.assertEqual(len(errors), 1, errors)
        self.assertIn(f"{M}TP01.effectIds[2]:", errors[0])

    # --- SCHEMA-01 AllyMonsterDef.effectIds ---
    def test_monster_effect_ids_shape(self):
        self.assert_rejects(M + "TP01.effectIds", monsters=lambda m, e, t: m[M + "TP01"].update(effectIds=[E + "TP01.A"]))
        self.assert_rejects(M + "TP01.effectIds", monsters=lambda m, e, t: m[M + "TP01"].update(effectIds=[E + "TP01.A", E + "TP01.A"]))
        self.assert_rejects(M + "TP01.effectIds", monsters=lambda m, e, t: m[M + "TP01"].update(effectIds=[E + "TP01.A", "Sacrifice"]))
        self.assert_rejects(M + "TP01.effectIds", monsters=lambda m, e, t: m[M + "TP01"].update(effectId=E + "TP01.A"))
        self.assert_rejects(M + "TP01.effectIds", monsters=lambda m, e, t: m[M + "TP01"].update(effectIds=[E + "TP01.A", 3]))

    def test_monster_rows_basic_schema(self):
        self.assert_rejects(M + "NM01.kind", monsters=lambda m, e, t: m[M + "NM01"].update(kind="TOP"))
        self.assert_rejects(M + "NM01.hp", monsters=lambda m, e, t: m[M + "NM01"].update(hp=0))
        self.assert_rejects(M + "NM01.def", monsters=lambda m, e, t: m[M + "NM01"].pop("def"))
        self.assert_rejects(M + "NM01.classId", monsters=lambda m, e, t: m[M + "NM01"].update(classId="NEC"))
        self.assert_rejects(M + "NM01.effectId", monsters=lambda m, e, t: m[M + "NM01"].update(effectId=E + "MISSING"))

    def test_monster_effect_permissions(self):
        # 클래스 카드 도메인 효과, 희생 전용 카드 효과, 다른 클래스 몬스터
        self.assert_rejects(M + "NM01.effectId", monsters=lambda m, e, t: m[M + "NM01"].update(effectId="EFF.NEC.SK02"))
        self.assert_rejects(M + "NM12.effectId", monsters=lambda m, e, t: m[M + "NM12"].update(effectId=E + "NM12"))
        self.assert_rejects(M + "NM05.effectId", monsters=lambda m, e, t: m[M + "NM05"].update(classId="CLASS.ELE"))

    def test_one_trait_one_reference(self):
        # 같은 효과 두 곳 참조 + 원래 효과 미참조
        errors = self.errors_for(monsters=lambda m, e, t: m[M + "NM07"].update(effectId=E + "NM06"))
        self.assertTrue(any(f"{E}NM06" in x and "한 곳" in x for x in errors), errors)
        self.assertTrue(any(f"{E}NM07" in x and "참조되지 않" in x for x in errors), errors)

        def orphan(m, e, t):
            t["EffectDef"].append({"id": E + "X01", "displayName": "고아", "kind": "Draw", "amount": 1})
        self.assert_rejects(E + "X01", monsters=orphan)

    # --- SCHEMA-02 CardDef.sacrificeMin/Max ---
    def test_sacrifice_range_shape(self):
        nm12 = "RD15_C_NEC_NM12"
        self.assert_rejects(nm12 + ".sacrificeMax", cards=lambda c: c[nm12].pop("sacrificeMax"))
        self.assert_rejects(nm12 + ".sacrificeMin", cards=lambda c: c[nm12].update(sacrificeMin=2))
        self.assert_rejects(nm12 + ".sacrificeMin", cards=lambda c: c[nm12].update(sacrificeMin=-1))
        self.assert_rejects(nm12 + ".sacrificeMax", cards=lambda c: c[nm12].update(sacrificeMax=0))
        self.assert_rejects(nm12 + ".sacrificeMax", cards=lambda c: c[nm12].update(sacrificeMax="1"))
        self.assert_rejects(nm12 + ".sacrificeMin", cards=lambda c: c[nm12].update(sacrificeMin=True))

    def test_sacrifice_range_placement(self):
        self.assert_rejects("RD15_C_NEC_GK01.sacrificeMin", cards=lambda c: c["RD15_C_NEC_GK01"].update(sacrificeMin=0, sacrificeMax=1))
        self.assert_rejects("RD15_C_NEC_NM01.sacrificeMin", cards=lambda c: c["RD15_C_NEC_NM01"].update(sacrificeMin=0, sacrificeMax=1))
        self.assert_rejects("RD15_C_NEC_SK01.sacrificeMin", cards=lambda c: c["RD15_C_NEC_SK01"].update(sacrificeMin=1, sacrificeMax=1))
        self.assert_rejects("RD15_C_NEC_NM12.sacrificeMin", cards=lambda c: (c["RD15_C_NEC_NM12"].pop("sacrificeMin"),
                                                                           c["RD15_C_NEC_NM12"].pop("sacrificeMax")))

    def test_monster_card_sacrifice_must_link_its_own_monster_trait(self):
        self.assert_rejects("RD15_C_NEC_NM01.effectIds[1]", cards=lambda c: c["RD15_C_NEC_NM01"].update(
            effectIds=["Sacrifice", "EFF.NEC.GK05"], sacrificeMin=0, sacrificeMax=1))
        self.assert_rejects("RD15_C_NEC_SK01.effectId", cards=lambda c: c["RD15_C_NEC_SK01"].update(effectId=E + "NM05"))

    # --- SCHEMA-04 amountPerSacrifice ---
    def test_amount_per_sacrifice_rules(self):
        tp = E + "TP03.A"
        self.assert_rejects(tp + ".amountPerSacrifice", monsters=lambda m, e, t: e[tp].update(amount=4))
        self.assert_rejects(tp + ".amountPerSacrifice", monsters=lambda m, e, t: e[tp].update(kind="Draw"))
        self.assert_rejects(tp + ".amountPerSacrifice", monsters=lambda m, e, t: e[tp].update(amountPerSacrifice=0))
        self.assert_rejects(tp + ".amountPerSacrifice", monsters=lambda m, e, t: e[tp].update(amountPerSacrifice=True))

        def on_monster(m, e, t):
            e[E + "NM05"].update(kind="Damage", amountPerSacrifice=1)
            e[E + "NM05"].pop("amount")
            e[E + "NM05"].pop("statusId")
        self.assert_rejects(E + "NM05.amountPerSacrifice", monsters=on_monster)

    # --- SCHEMA-03 entityCombatLimit ---
    def test_entity_combat_limit_rules(self):
        self.assert_rejects(E + "NM12.entityCombatLimit",
                            monsters=lambda m, e, t: e[E + "NM12"].update(entityCombatLimit=1, successRule="CardEnteredHand"))
        self.assert_rejects(E + "NM11.limitScope", monsters=lambda m, e, t: e[E + "NM11"].update(limitScope="Combat"))
        self.assert_rejects(E + "TP02.B.successRule", monsters=lambda m, e, t: e[E + "TP02.B"].pop("successRule"))
        self.assert_rejects(E + "TP02.B.entityCombatLimit", monsters=lambda m, e, t: e[E + "TP02.B"].update(entityCombatLimit=0))
        self.assert_rejects(E + "TP02.B.entityCombatLimit", monsters=lambda m, e, t: e[E + "TP02.B"].update(entityCombatLimit="2"))


if __name__ == "__main__":
    unittest.main()
