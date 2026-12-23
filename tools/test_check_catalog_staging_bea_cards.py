#!/usr/bin/env python3
"""IMP-039C (#193) BEA 카드 staging 계약 및 RD-18 §6.2·§6.4·§6.6 복합 효과(C1~C5, FIX-01~07) 테스트.

기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득 풀)과 RD-15 R3-D(효과·수치·제약)에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp039cBeaCardDataContractTests.cs와 같다.
"""
from __future__ import annotations

import copy
import pathlib
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
import trap_catalog_rules as traps  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
BEA = STAGING / "cards-bea.xlsx"
CLASSES = STAGING / "classes.xlsx"
STATUSES = STAGING / "statuses-buffs.xlsx"
RELICS = STAGING / "relics.xlsx"
NEC = STAGING / "cards-nec.xlsx"
MONSTERS_NEC = STAGING / "monsters-nec.xlsx"
MONSTERS_ELE = STAGING / "monsters-ele.xlsx"
CARDS_ELE = STAGING / "cards-ele.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

EXHAUST_CODES = {"GK01", "GK08"}

SINGLE_EFFECTS = {
    "EFF.BEA.SK01": ("Damage", 4, "CardPlayConfirmed", "EnemyOne", "SkillDamageFormula", None),
    "EFF.BEA.SK03": ("ApplyStatus", 1, "CardPlayConfirmed", "AllEnemyMonsters", None, "STATUS_WEAK"),
    "EFF.BEA.SK05": ("Shield", 5, "CardPlayConfirmed", "AllyOne", "ShieldAbsorbAndExpire", None),
    "EFF.BEA.SK06": ("ApplyStatus", 2, "CardPlayConfirmed", "EnemyOne", None, "STATUS_POISON"),
    "EFF.BEA.SK07": ("Damage", 3, "CardPlayConfirmed", "AllEnemyMonsters", "SkillDamageFormula", None),
    "EFF.BEA.GK02": ("Shield", 7, "CardPlayConfirmed", "SelectedEvolvableAlly", "ShieldAbsorbAndExpire", None),
    "EFF.BEA.GK05": ("Shield", 4, "CardPlayConfirmed", "AllEvolvableAllies", "ShieldAbsorbAndExpire", None),
}

COMPOSITE_EFFECTS = {
    "EFF.BEA.SK02": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Shield", "to": "SelectedAlly", "amount": 2},
        {"op": "Draw", "to": "Player", "amount": 1}]}],
    "EFF.BEA.SK04": [{"target": "SelectedLivingAlly", "when": {}, "steps": [
        {"op": "AllyAtkAdd", "amount": 2, "duration": "RoundEnd"}], "limit": "ActiveSameDefinition"}],
    "EFF.BEA.SK08": [{"target": "PreSelectedSequence", "when": {}, "limit": "OncePerEntity", "steps": [
        {"op": "MaxHpAdd", "to": "SelectedAlly", "amount": 2, "duration": "EntityOrBattleEnd"},
        {"op": "Shield", "to": "SelectedAlly", "amount": 3}]}],
    "EFF.BEA.GK01": [{"target": "SelectedActiveIncompleteAlly", "when": {}, "limit": "OncePerStage", "steps": [
        {"op": "AdvanceEvolutionProgress", "amount": 1}]}],
    "EFF.BEA.GK03": [{"target": "SelectedEvolvedAlly", "when": {}, "limit": "OncePerEntity", "steps": [
        {"op": "AllyAtkAdd", "amount": 3, "duration": "EntityOrBattleEnd"}]}],
    "EFF.BEA.GK04": [{"target": "RoundAllyEvolution", "when": {"trigger": "FirstValidAllyEvolution"},
                      "limit": "OncePerRoundRegistrationAndTrigger", "expireAt": "AfterRoundEndEvolution",
                      "steps": [{"op": "Draw", "to": "Player", "amount": 2}]}],
    "EFF.BEA.GK06": [{"target": "SelectedEnemy", "when": {"precondition": "LivingEvolvedAlly"}, "steps": [
        {"op": "Damage", "amount": 8, "mode": "SkillDamageFormula"}]}],
    "EFF.BEA.GK07": [{"target": "PreSelectedSequence", "when": {}, "limit": "OncePerEntity", "steps": [
        {"op": "MaxHpAdd", "to": "SelectedEvolvableAlly", "amount": 3, "duration": "EntityOrBattleEnd"},
        {"op": "Shield", "to": "SelectedEvolvableAlly", "amount": 3}]}],
    "EFF.BEA.GK08": [{"target": "SelectedDiscardCard", "when": {}, "steps": [
        {"op": "MoveToHand", "cardFilter": "OriginalMonsterCard"}]}],
}


def appendix_bea_cards() -> dict[str, dict]:
    cards = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 1.") or not raw.startswith("| `RD15_C_BEA_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        cards[cols[0].strip("`")] = {
            "name": cols[1], "kind": cols[3], "cost": int(cols[4]),
            "ref": cols[5].strip("`"), "pool": cols[6],
        }
    return cards


_LIFE = "EntityOrBattleEnd"


def _composite(branch: dict) -> dict:
    return {"kind": "Composite", "branches": [branch]}


def _seq(first: dict, second: dict, limit: str | None = None) -> dict:
    branch = {"target": "PreSelectedSequence", "when": {}, "steps": [first, second]}
    if limit:
        branch["limit"] = limit
    return _composite(branch)


# PM-FIX-01: (공식 ID, 다른 유효 패밀리·형태 또는 단일 kind로 바꾼 행, 오류 필드). 각 행은 그 패밀리 형태·공식 수치 검사는 통과한다.
PM_FIX01_BYPASSES = [
    # PM 발견 4건
    ("EFF.BEA.SK08", _seq({"op": "MaxHpAdd", "to": "SelectedEvolvableAlly", "amount": 2, "duration": _LIFE},
                          {"op": "Shield", "to": "SelectedEvolvableAlly", "amount": 3}, "OncePerEntity"), "branches"),
    ("EFF.BEA.GK07", _seq({"op": "MaxHpAdd", "to": "SelectedAlly", "amount": 3, "duration": _LIFE},
                          {"op": "Shield", "to": "SelectedAlly", "amount": 3}, "OncePerEntity"), "branches"),
    ("EFF.BEA.GK03", _composite({"target": "SelectedEnemy", "when": {"precondition": "LivingEvolvedAlly"},
                                 "steps": [{"op": "Damage", "amount": 3, "mode": "SkillDamageFormula"}]}), "branches"),
    ("EFF.BEA.GK06", _composite({"target": "SelectedEvolvedAlly", "when": {}, "limit": "OncePerEntity",
                                 "steps": [{"op": "AllyAtkAdd", "amount": 8, "duration": _LIFE}]}), "branches"),
    # 추가 우회: 다른 F11 형태, 패밀리 교차(F16↔F17, F7→F16, F16→F11), 단일 kind
    ("EFF.BEA.SK02", _seq({"op": "Draw", "to": "Player", "amount": 2}, {"op": "Shield", "to": "SelectedAlly", "amount": 1}), "branches"),
    ("EFF.BEA.SK02", _seq({"op": "MaxHpAdd", "to": "SelectedAlly", "amount": 2, "duration": _LIFE},
                          {"op": "Shield", "to": "SelectedAlly", "amount": 1}, "OncePerEntity"), "branches"),
    ("EFF.BEA.GK04", _composite({"target": "SelectedActiveIncompleteAlly", "when": {}, "limit": "OncePerStage",
                                 "steps": [{"op": "AdvanceEvolutionProgress", "amount": 1}]}), "branches"),
    ("EFF.BEA.GK01", _composite({"target": "RoundAllyEvolution", "when": {"trigger": "FirstValidAllyEvolution"},
                                 "limit": "OncePerRoundRegistrationAndTrigger", "expireAt": "AfterRoundEndEvolution",
                                 "steps": [{"op": "Draw", "to": "Player", "amount": 1}]}), "branches"),
    ("EFF.BEA.GK08", _composite({"target": "SelectedEvolvedAlly", "when": {}, "limit": "OncePerEntity",
                                 "steps": [{"op": "AllyAtkAdd", "amount": 3, "duration": _LIFE}]}), "branches"),
    ("EFF.BEA.GK06", _seq({"op": "Draw", "to": "Player", "amount": 8}, {"op": "Shield", "to": "SelectedAlly", "amount": 1}), "branches"),
    ("EFF.BEA.SK02", {"kind": "Shield", "applicationMode": "Grant", "amount": 2, "triggerEvent": "CardPlayConfirmed",
                      "targetScope": "AllyOne", "sourceFilter": "ShieldAbsorbAndExpire"}, "kind"),
    ("EFF.BEA.GK06", {"kind": "Damage", "applicationMode": "Grant", "amount": 8, "triggerEvent": "CardPlayConfirmed",
                      "targetScope": "EnemyOne", "sourceFilter": "SkillDamageFormula"}, "kind"),
]


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


class BeaWorkbookContractTests(unittest.TestCase):
    def test_card_effect_pool_rows_match_rd18_appendix_and_rd15(self):
        # 함정 6종은 test_trap_catalog_rules.py가 대조한다 (IMP-093)
        official = {k: v for k, v in appendix_bea_cards().items() if not traps.is_trap_card_id(k)}
        self.assertEqual(len(official), 36)
        start = {cid for cid, card in official.items() if card["pool"].startswith("시작 덱")}
        self.assertEqual(start, {"RD15_C_BEA_SM01", "RD15_C_BEA_SS01"})

        wb = read_rows(BEA)
        self.assertEqual(set(wb), {"CardDef", "EffectDef", "PoolDef"})
        cards = {k: v for k, v in by_id(wb["CardDef"]).items() if not traps.is_trap_card_id(k)}
        effects = {k: v for k, v in by_id(wb["EffectDef"]).items() if not traps.is_trap_effect_id(k)}
        pools = by_id(wb["PoolDef"])
        self.assertEqual(len(cards), 34)
        self.assertEqual(len(effects), 16)
        self.assertEqual(len(pools), 2)
        self.assertEqual(set(cards), set(official) - start)
        self.assertFalse(any("_EV" in cid for cid in cards))

        for cid, card in cards.items():
            exp = official[cid]
            self.assertEqual(card["displayName"], exp["name"], cid)
            self.assertEqual(card["kind"], exp["kind"], cid)
            self.assertEqual(card["classId"], "CLASS.BEA", cid)
            self.assertEqual(card["cost"], exp["cost"], cid)
            self.assertNotIn("effectIds", card, cid)
            suffix = cid.rsplit("_", 1)[1]
            self.assertEqual(card.get("exhaust") is True, suffix in EXHAUST_CODES, cid)
            if exp["kind"] == "Monster":
                self.assertEqual(card["monsterId"], exp["ref"], cid)
                self.assertNotIn("effectId", card, cid)
            else:
                self.assertEqual(card["effectId"], exp["ref"], cid)
                self.assertNotIn("monsterId", card, cid)

        self.assertEqual(set(effects), set(SINGLE_EFFECTS) | set(COMPOSITE_EFFECTS))
        for eid, exp in SINGLE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual((row["kind"], row["amount"], row["triggerEvent"], row["targetScope"],
                              row.get("sourceFilter"), row.get("statusId")), exp, eid)
            self.assertEqual(row["applicationMode"], "Grant", eid)
            self.assertNotIn("branches", row, eid)
        for eid, exp_branches in COMPOSITE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual(row["kind"], "Composite", eid)
            self.assertEqual(row["branches"], exp_branches, eid)
            for forbidden in ("limitScope", "limitCount", "successRule"):
                self.assertNotIn(forbidden, row, eid)

        self.assertEqual(len(pools["POOL.CLASS.BEA"]["entries"]), 32 + 6)
        self.assertIn("RD15_C_BEA_SS01", pools["POOL.CLASS.BEA"]["entries"])
        self.assertNotIn("RD15_C_BEA_SM01", pools["POOL.CLASS.BEA"]["entries"])
        self.assertEqual(pools["POOL.TOP.BEA"]["entries"], ["RD15_C_BEA_TP01", "RD15_C_BEA_TP02", "RD15_C_BEA_TP03"])
        self.assertFalse(set(pools["POOL.CLASS.BEA"]["entries"]) & set(pools["POOL.TOP.BEA"]["entries"]))

    def test_staging_alone_and_full_directory_pending_formula(self):
        alone = staging.validate_workbooks([BEA])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(len(alone["pending_external_references"]), 55 + 8)
        self.assertEqual(alone["resolved_internal_references"], 50 + 12)
        self.assertEqual(sum(1 for p in alone["pending_external_references"] if p["owner_domain"] == "monsters-bea.xlsx"), 18)

        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-040D~041C 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        # IMP-040D: 20 - HOL 몬스터 19 = 1 (CUR_001), 해소 727 + 19 + classId 19 + statusId 2 + 내부 16 = 783
        # IMP-039E: CUR_001 해소 → 공통 몬스터 7건 보류, 해소 783 + CUR_001 1 + 내부 44 + statusId 8 = 836
        # IMP-040E: 공통 몬스터 7건 해소 + 특성 참조 4건 → 보류 0, 해소 836 + 7 + 4 = 847
        self.assertEqual(len(full["pending_external_references"]), 20 - 19 - 1 + 7 - 7)
        self.assertEqual(full["resolved_internal_references"], 727 + 19 + 19 + 2 + 16 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66, IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        self.assertEqual(sum(1 for p in full["pending_external_references"] if p["owner_domain"] == "monsters-bea.xlsx"), 0)


class BeaContractMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def run_edit(self, edit):
        tables = copy.deepcopy(self.base)
        edit(tables)
        return validate_tables(tables)

    def test_c1_fix01_f7_gk08_exhaust_only_and_nec_sk07_preserved(self):
        # GK08 exhaust 제거 거부
        rep = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_GK08"].pop("exhaust", None))
        self.assertFalse(rep["ok"])
        self.assertTrue(any("RD15_C_BEA_GK08.exhaust" in e for e in rep["errors"]), rep["errors"])

        # GK08에 루트 한도 부여 거부
        rep_lim = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK08"].update(
            {"limitScope": "Round", "limitCount": 1, "successRule": "CardMovedToHand"}))
        self.assertFalse(rep_lim["ok"])

        # 비-GK08 (NEC SK07)에 exhaust=True여도 F7 한도 생략 거부
        def strip_sk07(t):
            by_id(t["cards-nec.xlsx"]["CardDef"])["RD15_C_NEC_SK07"]["exhaust"] = True
            eff = by_id(t["cards-nec.xlsx"]["EffectDef"])["EFF.NEC.SK07"]
            for k in ("limitScope", "limitCount", "successRule"):
                eff.pop(k, None)
        rep_nec = self.run_edit(strip_sk07)
        self.assertFalse(rep_nec["ok"])
        self.assertTrue(any("EFF.NEC.SK07.limitScope" in e for e in rep_nec["errors"]), rep_nec["errors"])

    def test_c2_fix02_f11_new_shapes_rejections(self):
        # SK02에 limit 추가 거부
        r1 = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.SK02"]["branches"][0].update({"limit": "OncePerEntity"}))
        self.assertFalse(r1["ok"])
        # SK08 OncePerEntity 누락 거부
        r2 = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.SK08"]["branches"][0].pop("limit"))
        self.assertFalse(r2["ok"])
        # SK08 duration 오기 거부
        r3 = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.SK08"]["branches"][0]["steps"][0].update({"duration": "NextRoundEnd"}))
        self.assertFalse(r3["ok"])
        # GK07 대상 불일치 거부
        r4 = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK07"]["branches"][0]["steps"][1].update({"to": "SelectedAlly"}))
        self.assertFalse(r4["ok"])

    def test_pm_fix01_official_ids_bind_approved_family_and_shape(self):
        # PM-FIX-01: 공식 ID별 수치·패밀리별 형태가 각각 유효해도, 그 ID에 승인되지 않은 패밀리·형태·단일 kind는 거부한다.
        # 표는 C# Imp039cBeaCardDataContractTests.PmFix01Bypasses와 같다.
        for eid, row, field in PM_FIX01_BYPASSES:
            with self.subTest(effect=eid, row=row):
                def edit(t, eid=eid, row=row):
                    effects = t["cards-bea.xlsx"]["EffectDef"]
                    i = [r["id"] for r in effects].index(eid)
                    effects[i] = {"id": eid, "displayName": effects[i]["displayName"], **copy.deepcopy(row)}
                rep = self.run_edit(edit)
                expected = f"cards-bea.xlsx/EffectDef/{eid}.{field}: 공식 BEA 효과 '{eid}'"
                self.assertTrue(any(e.startswith(expected) for e in rep["errors"]), (expected, rep["errors"]))
        self.assertTrue(self.run_edit(lambda t: None)["ok"])

    def test_c3_c4_c5_fix03_fix04_f16_f17_rejections(self):
        # GK01: amount!=1, pathId 금지, exhaust 필수
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK01"]["branches"][0]["steps"][0].update({"amount": 2}))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK01"]["branches"][0]["steps"][0].update({"pathId": "EVO.BEA.00"}))["ok"])
        r_ex = self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_GK01"].pop("exhaust", None))
        self.assertFalse(r_ex["ok"])
        self.assertTrue(any("RD15_C_BEA_GK01.exhaust" in e for e in r_ex["errors"]), r_ex["errors"])

        # GK03: duration 오기, limit 누락, amount 오기
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK03"]["branches"][0]["steps"][0].update({"duration": "RoundEnd"}))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK03"]["branches"][0].pop("limit"))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK03"]["branches"][0]["steps"][0].update({"amount": 2}))["ok"])

        # GK06: precondition 누락, limit 금지, amount 오기
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK06"]["branches"][0]["when"].clear())["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK06"]["branches"][0].update({"limit": "OncePerEntity"}))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK06"]["branches"][0]["steps"][0].update({"amount": 9}))["ok"])

        # GK04 (F17): expireAt 누락, limit 오기, trigger 오기, 루트 한도 금지, amount 오기
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK04"]["branches"][0].pop("expireAt"))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK04"]["branches"][0].update({"limit": "OncePerRound"}))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK04"]["branches"][0]["when"].clear())["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK04"].update({"limitScope": "Round"}))["ok"])
        self.assertFalse(self.run_edit(lambda t: by_id(t["cards-bea.xlsx"]["EffectDef"])["EFF.BEA.GK04"]["branches"][0]["steps"][0].update({"amount": 3}))["ok"])

    def test_fix05_and_fix06_class_ownership_ability_and_reference_sites(self):
        # FIX-05: NEC 카드가 BEA 효과 참조 거부
        def nec_uses_bea(t):
            c = by_id(t["cards-nec.xlsx"]["CardDef"])["RD15_C_NEC_SK01"]
            c["effectId"] = "EFF.BEA.GK01"
            c["exhaust"] = True
        rep = self.run_edit(nec_uses_bea)
        self.assertFalse(rep["ok"])
        self.assertTrue(any("RD15_C_NEC_SK01.effectId" in e and "EFF.BEA.GK01" in e for e in rep["errors"]), rep["errors"])

        # FIX-05: 비-BEA 도메인에서 AdvanceEvolutionProgress 정의 시 Evolution 능력 권한 거부
        def nec_defines_evo_progress(t):
            by_id(t["cards-nec.xlsx"]["CardDef"])["RD15_C_NEC_SK01"]["exhaust"] = True
            eff = by_id(t["cards-nec.xlsx"]["EffectDef"])["EFF.NEC.SK01"]
            eff.clear()
            eff.update({"id": "EFF.NEC.SK01", "displayName": "위반", "kind": "Composite",
                        "branches": copy.deepcopy(COMPOSITE_EFFECTS["EFF.BEA.GK01"])})
        rep_ab = self.run_edit(nec_defines_evo_progress)
        self.assertFalse(rep_ab["ok"])
        self.assertTrue(any("RD15_C_NEC_SK01.effectId" in e and "Evolution" in e for e in rep_ab["errors"]), rep_ab["errors"])

        # FIX-06: 스킬 전용 효과 참조 위치 제한 (CardDef.effectIds, Monster CardDef, AllyMonsterDef, RelicDef, NodeBuffDef, FloorEffectDef)
        for eid in ("EFF.BEA.SK02", "EFF.BEA.GK01", "EFF.BEA.GK03", "EFF.BEA.GK04", "EFF.BEA.GK06", "EFF.BEA.GK08", "EFF.ELE.GK05"):
            with self.subTest(effect=eid):
                def card_ids(t, eid=eid):
                    c = by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_SK01"]
                    c.pop("effectId", None)
                    c["effectIds"] = [eid, "EFF.BEA.SK01"]
                r_cids = self.run_edit(card_ids)
                self.assertTrue(any(f"cards-bea.xlsx/CardDef/RD15_C_BEA_SK01.effectIds[0]" in e and "스킬 카드의 effectId 단독" in e for e in r_cids["errors"]), r_cids["errors"])

                r_mcard = self.run_edit(lambda t, eid=eid: by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_NM01"].update({"effectId": eid}))
                self.assertTrue(any("cards-bea.xlsx/CardDef/RD15_C_BEA_NM01.effectId" in e and "스킬 카드의 effectId 단독" in e for e in r_mcard["errors"]), r_mcard["errors"])

                r_mon = self.run_edit(lambda t, eid=eid: by_id(t["monsters-ele.xlsx"]["AllyMonsterDef"])["RD15_M_ELE_NM01"].update({"effectId": eid}))
                self.assertTrue(any("monsters-ele.xlsx/AllyMonsterDef/RD15_M_ELE_NM01.effectId" in e and "스킬 카드의 effectId 단독" in e for e in r_mon["errors"]), r_mon["errors"])

                r_rel = self.run_edit(lambda t, eid=eid: by_id(t["relics.xlsx"]["RelicDef"])["RD17-N01"].update({"effectId": eid}))
                self.assertTrue(any("relics.xlsx/RelicDef/RD17-N01.effectId" in e and "스킬 카드의 effectId 단독" in e for e in r_rel["errors"]), r_rel["errors"])

                r_node = self.run_edit(lambda t, eid=eid: by_id(t["statuses-buffs.xlsx"]["NodeBuffDef"])["NB.ALLY_ATK"].update({"effectId": eid}))
                self.assertTrue(any("statuses-buffs.xlsx/NodeBuffDef/NB.ALLY_ATK.effectId" in e and "스킬 카드의 effectId 단독" in e for e in r_node["errors"]), r_node["errors"])

                r_fl = self.run_edit(lambda t, eid=eid: by_id(t["statuses-buffs.xlsx"]["FloorEffectDef"])["FD.CRUSADE_PRESSURE"].update({"effectId": eid}))
                self.assertTrue(any("statuses-buffs.xlsx/FloorEffectDef/FD.CRUSADE_PRESSURE.effectId" in e and "스킬 카드의 effectId 단독" in e for e in r_fl["errors"]), r_fl["errors"])


if __name__ == "__main__":
    unittest.main()
