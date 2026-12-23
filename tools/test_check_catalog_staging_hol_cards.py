#!/usr/bin/env python3
"""IMP-039D (#194) HOL 카드 staging 계약과 RD-18 §6.8 (D-1 F11 확장·단일 Heal, D-2 F19, D-3 F20, FIX-01~07) 테스트.

기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득 풀)과 RD-15 R3-E(효과·수치·제약·Exhaust)에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp039dHolCardDataContractTests.cs와 같다.
정적 데이터 계약만 검사한다. 회복 가능 대상 판정·Healed·다중 회복 선택·부활 필터·결과 Shield의 실행은 후속 런타임 책임이다.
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
HOL = STAGING / "cards-hol.xlsx"
CLASSES = STAGING / "classes.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "cards-hol.xlsx"

EXHAUST_CODES = {"SK04", "SK05", "RK01", "RK02", "RK03", "RK04"}

# RD-15 R3-E 단일 효과 6종: (kind, amount, targetScope, sourceFilter)
SINGLE_EFFECTS = {
    "EFF.HOL.SK01": ("Shield", 2, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
    "EFF.HOL.SK03": ("Damage", 7, "EnemyOne", "SkillDamageFormula"),
    "EFF.HOL.SK04": ("Damage", 5, "AllEnemyMonsters", "SkillDamageFormula"),
    "EFF.HOL.SK05": ("Shield", 5, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
    "EFF.HOL.SK08": ("Shield", 7, "AllyOne", "ShieldAbsorbAndExpire"),
    "EFF.HOL.HK02": ("Heal", 8, "SelectedHealableAlly", None),
}


def _seq(first: dict, second: dict, when: dict | None = None) -> list:
    return [{"target": "PreSelectedSequence", "when": when or {}, "steps": [first, second]}]


def _revive(step: dict) -> list:
    return [{"target": "SelectedReviveCandidate", "when": {}, "steps": [step]}]


COMPOSITE_EFFECTS = {
    "EFF.HOL.SK02": _seq({"op": "Damage", "to": "SelectedEnemy", "amount": 5, "mode": "SkillDamageFormula"},
                         {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_WEAK", "amount": 1, "after": "Survived"}),
    "EFF.HOL.SK06": _seq({"op": "RemoveStatus", "to": "SelectedAlly", "statusId": "STATUS_POISON", "all": True},
                         {"op": "Shield", "to": "SelectedAlly", "amount": 2}, {"precondition": "SelectedAllyHasStatus"}),
    "EFF.HOL.SK07": _seq({"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BIND", "amount": 1},
                         {"op": "Shield", "to": "SelectedAlly", "amount": 3}),
    "EFF.HOL.HK01": _seq({"op": "Heal", "to": "SelectedHealableAlly", "amount": 3},
                         {"op": "Shield", "to": "SelectedHealableAlly", "amount": 2, "after": "Healed"}),
    "EFF.HOL.HK03": [{"target": "SelectedHealableAllies", "when": {}, "minTargets": 1, "maxTargets": 2,
                      "steps": [{"op": "Heal", "amount": 4}]}],
    "EFF.HOL.HK04": _seq({"op": "Heal", "to": "SelectedHealableAlly", "amount": 5},
                         {"op": "Draw", "to": "Player", "amount": 1, "after": "Healed"}),
    "EFF.HOL.RK01": _revive({"op": "Revive", "candidateFilter": "EligibleOriginal"}),
    "EFF.HOL.RK02": _revive({"op": "Revive", "candidateFilter": "OriginalCostAtMost", "maxCost": 1}),
    "EFF.HOL.RK03": _revive({"op": "Revive", "candidateFilter": "EligibleOriginal", "onRevived": [{"op": "Shield", "amount": 6}]}),
    "EFF.HOL.RK04": _revive({"op": "Revive", "candidateFilter": "HasOwnOnReviveTrait", "onRevived": [{"op": "Shield", "amount": 3}]}),
}


def appendix_hol_cards() -> dict[str, dict]:
    cards = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 1.") or not raw.startswith("| `RD15_C_HOL_"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        cards[cols[0].strip("`")] = {"name": cols[1], "kind": cols[3], "cost": int(cols[4]),
                                     "ref": cols[5].strip("`"), "pool": cols[6]}
    return cards


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class HolWorkbookContractTests(unittest.TestCase):
    def test_34_cards_and_2_pools_match_rd18_appendix_and_exhaust_6(self):
        official = appendix_hol_cards()
        self.assertEqual(len(official), 36)
        start = {cid for cid, card in official.items() if card["pool"].startswith("시작 덱")}
        self.assertEqual(start, {"RD15_C_HOL_SM01", "RD15_C_HOL_SS01"})

        wb = read_rows(HOL)
        self.assertEqual(set(wb), {"CardDef", "EffectDef", "PoolDef"})
        cards, effects, pools = by_id(wb["CardDef"]), by_id(wb["EffectDef"]), by_id(wb["PoolDef"])
        self.assertEqual((len(cards), len(effects), len(pools)), (34, 16, 2))
        self.assertEqual(len(wb["CardDef"]) + len(wb["EffectDef"]) + len(wb["PoolDef"]), 52)
        self.assertEqual(set(cards), set(official) - start)

        for cid, card in cards.items():
            exp = official[cid]
            self.assertEqual(card["displayName"], exp["name"], cid)
            self.assertEqual(card["kind"], exp["kind"], cid)
            self.assertEqual(card["classId"], "CLASS.HOL", cid)
            self.assertEqual(card["cost"], exp["cost"], cid)
            self.assertNotIn("effectIds", card, cid)
            self.assertEqual(card.get("exhaust") is True, cid.rsplit("_", 1)[1] in EXHAUST_CODES, cid)
            if exp["kind"] == "Monster":
                self.assertEqual(card["monsterId"], exp["ref"], cid)
                self.assertNotIn("effectId", card, cid)
                self.assertNotIn("exhaust", card, cid)
            else:
                self.assertEqual(card["effectId"], exp["ref"], cid)
                self.assertNotIn("monsterId", card, cid)
        self.assertEqual(sum(1 for c in cards.values() if c.get("exhaust") is True), 6)
        self.assertEqual(sum(1 for c in cards.values() if c["kind"] == "Monster"), 18)

        class_entries = pools["POOL.CLASS.HOL"]["entries"]
        top_entries = pools["POOL.TOP.HOL"]["entries"]
        self.assertEqual(len(class_entries), 32)
        self.assertEqual(len(set(class_entries)), 32)
        self.assertEqual(set(class_entries), {c for c, e in official.items() if e["pool"] == "클래스 보상"} | {"RD15_C_HOL_SS01"})
        self.assertNotIn("RD15_C_HOL_SM01", class_entries)
        self.assertEqual(top_entries, ["RD15_C_HOL_TP01", "RD15_C_HOL_TP02", "RD15_C_HOL_TP03"])
        self.assertFalse(set(class_entries) & set(top_entries))

    def test_16_effects_match_official_single_f11_f19_f20_contracts(self):
        effects = by_id(read_rows(HOL)["EffectDef"])
        self.assertEqual(set(effects), set(SINGLE_EFFECTS) | set(COMPOSITE_EFFECTS))
        for eid, (kind, amount, scope, source) in SINGLE_EFFECTS.items():
            row = effects[eid]
            expected = {"id": eid, "displayName": row["displayName"], "kind": kind, "applicationMode": "Grant",
                        "amount": amount, "triggerEvent": "CardPlayConfirmed", "targetScope": scope}
            if source:
                expected["sourceFilter"] = source
            self.assertEqual(row, expected, eid)
        for eid, branches in COMPOSITE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual(set(row), {"id", "displayName", "kind", "branches"}, eid)
            self.assertEqual(row["kind"], "Composite", eid)
            self.assertEqual(json.dumps(row["branches"], sort_keys=True), json.dumps(branches, sort_keys=True), eid)
        # FIX-01 분류: REUSE 6 (단일 5 + F11 기존 형태 SK06), EXTEND 5 (F11 신규 4 + 단일 Heal), NEW 5 (F19 1 + F20 4)
        families = {eid: staging.composite_family(b) for eid, b in COMPOSITE_EFFECTS.items()}
        self.assertEqual(sorted(e for e, f in families.items() if f == "F11"),
                         ["EFF.HOL.HK01", "EFF.HOL.HK04", "EFF.HOL.SK02", "EFF.HOL.SK06", "EFF.HOL.SK07"])
        self.assertEqual([e for e, f in families.items() if f == "F19"], ["EFF.HOL.HK03"])
        self.assertEqual(sorted(e for e, f in families.items() if f == "F20"),
                         ["EFF.HOL.RK01", "EFF.HOL.RK02", "EFF.HOL.RK03", "EFF.HOL.RK04"])

    def test_existing_start_cards_and_light_preserved(self):
        classes = read_rows(CLASSES)
        cards = by_id(classes["CardDef"])
        self.assertEqual(cards["RD15_C_HOL_SS01"]["effectId"], "EFF.HOL.LIGHT")
        light = by_id(classes["EffectDef"])["EFF.HOL.LIGHT"]
        self.assertEqual(light["branches"], [
            {"target": "SelectedLivingAlly", "when": {"hp": "Full"}, "steps": [{"op": "Shield", "amount": 3}]},
            {"target": "SelectedLivingAlly", "when": {"hp": "BelowMax"}, "steps": [{"op": "Heal", "amount": 4}]}])
        self.assertEqual(by_id(classes["PoolDef"])["POOL.START.HOL"]["entries"],
                         ["RD15_C_HOL_SM01", "RD15_C_HOL_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03"])
        self.assertEqual(staging.ABILITY_CLASSES["CombatHeal"], ("CLASS.HOL", "CLASS.NEU"))
        self.assertEqual(staging.ABILITY_CLASSES["Revive"], ("CLASS.HOL",))

    def test_staging_alone_pending_56_resolved_50_and_full_pending_20_resolved_727(self):
        alone = staging.validate_workbooks([HOL])
        self.assertTrue(alone["ok"], alone["errors"])
        pending = alone["pending_external_references"]
        self.assertEqual(len(pending), 56)
        by_kind = {}
        for p in pending:
            key = (p["field"].rsplit(".", 1)[-1].split("[")[0], p["owner_domain"])
            by_kind[key] = by_kind.get(key, 0) + 1
        self.assertEqual(by_kind, {("classId", "classes.xlsx"): 34, ("entries", "classes.xlsx"): 1,
                                   ("monsterId", "monsters-hol.xlsx"): 18, ("statusId", "statuses-buffs.xlsx"): 3})
        self.assertEqual(alone["resolved_internal_references"], 50)  # effectId 16 + 클래스 풀 31 + TOP 3
        self.assertEqual(alone["table_counts"], {"CardDef": 34, "EffectDef": 16, "PoolDef": 2})

        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-039E~041C 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        owners = sorted(p["owner_domain"] for p in full["pending_external_references"])
        # IMP-040D: 기존 20건 중 HOL 몬스터 19건 전량 해소 → CUR_001(cards-common.xlsx) 1건만 잔여
        # IMP-039E: CUR_001 해소, 공통 몬스터(monsters-common.xlsx) 7건 보류
        # IMP-040E: monsters-common.xlsx 제공으로 공통 몬스터 7건 해소 → 보류 0건
        self.assertEqual(owners, [])
        # IMP-040D: 기준 727 + HOL 몬스터 해소 19 + classId 19 + statusId 2 + 내부 16 = 783
        # IMP-039E: 783 + CUR_001 1 + 내부 44 + statusId 8 = 836, IMP-040E: 836 + 7 + 특성 참조 4 = 847
        self.assertEqual(full["resolved_internal_references"], 727 + 19 + 19 + 2 + 16 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66, IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        counts = full["table_counts"]
        self.assertEqual((counts["CardDef"], counts["EffectDef"], counts["PoolDef"]), (192, 183 + 4 + 6 + 2 + 10, 16))
        self.assertEqual(sum(counts.values()), 517 + 11 + 26 + 12 + 25 + 53 + 20)  # IMP-040E: 11, IMP-041A: 26, IMP-041B: 12, IMP-041C: 25, IMP-043B: 53


def _set_effect(t, eid, row):
    effects = t[DOM]["EffectDef"]
    i = [r["id"] for r in effects].index(eid)
    effects[i] = {"id": eid, "displayName": effects[i]["displayName"], **copy.deepcopy(row)}


def _set_branches(eid, branches):
    return lambda t: _set_effect(t, eid, {"kind": "Composite", "branches": branches})


def _edit_step(eid, j, **changes):
    def edit(t):
        step = by_id(t[DOM]["EffectDef"])[eid]["branches"][0]["steps"][j]
        for k, v in changes.items():
            if v is None:
                step.pop(k, None)
            else:
                step[k] = v
    return edit


def _edit_branch(eid, **changes):
    def edit(t):
        branch = by_id(t[DOM]["EffectDef"])[eid]["branches"][0]
        for k, v in changes.items():
            if v is None:
                branch.pop(k, None)
            else:
                branch[k] = v
    return edit


def _edit_card(cid, **changes):
    def edit(t):
        card = by_id(t[DOM]["CardDef"])[cid]
        for k, v in changes.items():
            if v is None:
                card.pop(k, None)
            else:
                card[k] = v
    return edit


def _edit_row(eid, **changes):
    def edit(t):
        row = by_id(t[DOM]["EffectDef"])[eid]
        for k, v in changes.items():
            if v is None:
                row.pop(k, None)
            else:
                row[k] = v
    return edit


_SINGLE_HEAL = {"kind": "Heal", "applicationMode": "Grant", "amount": 4, "triggerEvent": "CardPlayConfirmed",
                "targetScope": "SelectedHealableAlly"}
_SINGLE_SHIELD = {"kind": "Shield", "applicationMode": "Grant", "amount": 2, "triggerEvent": "CardPlayConfirmed",
                  "targetScope": "AllLivingAllyMonsters", "sourceFilter": "ShieldAbsorbAndExpire"}

# (설명, 편집, 오류 접두사, 오류 문구 조각). 각 사례는 정확한 파일/테이블/ID.필드와 원인을 기대한다. C# 표와 같다.
REJECTIONS = [
    # 공식 ID·수치·비용 변경
    ("card cost", _edit_card("RD15_C_HOL_SK01", cost=2), f"{DOM}/CardDef/RD15_C_HOL_SK01.cost", "공식 HOL 카드"),
    ("card name", _edit_card("RD15_C_HOL_NM01", displayName="이단자"), f"{DOM}/CardDef/RD15_C_HOL_NM01.displayName", "공식 HOL 카드"),
    ("card monsterId", _edit_card("RD15_C_HOL_TP01", monsterId="RD15_M_HOL_TP02"), f"{DOM}/CardDef/RD15_C_HOL_TP01.monsterId", "공식 HOL 카드"),
    ("unknown hol card", lambda t: t[DOM]["CardDef"].append({"id": "RD15_C_HOL_SK09", "displayName": "임의", "kind": "Skill",
                                                            "classId": "CLASS.HOL", "cost": 1, "effectId": "EFF.HOL.SK01"}),
     f"{DOM}/CardDef/RD15_C_HOL_SK09.id", "공식 HOL 카드 34종"),
    ("single amount", _edit_row("EFF.HOL.SK03", amount=8), f"{DOM}/EffectDef/EFF.HOL.SK03.amount", "공식 HOL 효과"),
    ("single scope", _edit_row("EFF.HOL.SK01", targetScope="AllyOne"), f"{DOM}/EffectDef/EFF.HOL.SK01.targetScope", "공식 HOL 효과"),
    ("unknown hol effect", lambda t: t[DOM]["EffectDef"].append({"id": "EFF.HOL.SK09", "displayName": "임의", **_SINGLE_SHIELD}),
     f"{DOM}/EffectDef/EFF.HOL.SK09.id", "공식 HOL 효과 16종"),
    # F11 형태 바꿔치기 (각각 유효한 F11 형태)
    ("SK02 as SK07 form", _set_branches("EFF.HOL.SK02", COMPOSITE_EFFECTS["EFF.HOL.SK07"]),
     f"{DOM}/EffectDef/EFF.HOL.SK02.branches", "공식 HOL 효과"),
    ("SK02 as ELE GK08 form", _set_branches("EFF.HOL.SK02", _seq(
        {"op": "Damage", "to": "SelectedEnemy", "amount": 5, "mode": "SkillDamageFormula"},
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_WEAK", "amount": 1, "after": "Survived"},
        {"precondition": "LivingAllyFusionResult"})), f"{DOM}/EffectDef/EFF.HOL.SK02.branches", "공식 HOL 효과"),
    ("HK04 as HK01 form", _set_branches("EFF.HOL.HK04", COMPOSITE_EFFECTS["EFF.HOL.HK01"]),
     f"{DOM}/EffectDef/EFF.HOL.HK04.branches", "공식 HOL 효과"),
    ("SK02 weak amount", _edit_step("EFF.HOL.SK02", 1, amount=2), f"{DOM}/EffectDef/EFF.HOL.SK02.branches", "공식 HOL 효과"),
    ("SK07 bind -> stun", _edit_step("EFF.HOL.SK07", 0, statusId="STATUS_STUN"), f"{DOM}/EffectDef/EFF.HOL.SK07.branches", "공식 HOL 효과"),
    ("SK06 poison -> burn", _edit_step("EFF.HOL.SK06", 0, statusId="STATUS_BURN"), f"{DOM}/EffectDef/EFF.HOL.SK06.branches", "공식 HOL 효과"),
    # 잘못된 Healed·Survived 조건
    ("SK02 after Healed", _edit_step("EFF.HOL.SK02", 1, after="Healed"),
     f"{DOM}/EffectDef/EFF.HOL.SK02.branches[0].steps[1].after", "선행 피해 결과 조건"),
    ("HK01 after Survived", _edit_step("EFF.HOL.HK01", 1, after="Survived"),
     f"{DOM}/EffectDef/EFF.HOL.HK01.branches[0].steps[1].after", "선행 회복 결과 조건"),
    ("HK04 after missing", _edit_step("EFF.HOL.HK04", 1, after=None),
     f"{DOM}/EffectDef/EFF.HOL.HK04.branches[0].steps[1]", "필수·금지 필드"),
    ("SK07 after Healed", _edit_step("EFF.HOL.SK07", 1, after="Healed"),
     f"{DOM}/EffectDef/EFF.HOL.SK07.branches[0].steps[1]", "필수·금지 필드"),
    ("HK01 when precondition", _edit_branch("EFF.HOL.HK01", when={"precondition": "SelectedAllyHasStatus"}),
     f"{DOM}/EffectDef/EFF.HOL.HK01.branches[0].when", "분기 조건"),
    # 잘못된 회복 대상
    ("HK01 to SelectedAlly", _edit_step("EFF.HOL.HK01", 0, to="SelectedAlly"),
     f"{DOM}/EffectDef/EFF.HOL.HK01.branches[0].steps", "승인된 순차 효과 형태"),
    ("HK02 scope AllyOne", _edit_row("EFF.HOL.HK02", targetScope="AllyOne"), f"{DOM}/EffectDef/EFF.HOL.HK02.targetScope", "공식 HOL 효과"),
    ("healable scope on shield", _edit_row("EFF.HOL.SK08", targetScope="SelectedHealableAlly"),
     f"{DOM}/EffectDef/EFF.HOL.SK08.targetScope", "Heal 전용"),
    ("HK02 extra field", _edit_row("EFF.HOL.HK02", sourceFilter="ShieldAbsorbAndExpire"),
     f"{DOM}/EffectDef/EFF.HOL.HK02.sourceFilter", "승인되지 않은 필드"),
    # F19 HK03
    ("HK03 minTargets 0", _edit_branch("EFF.HOL.HK03", minTargets=0), f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0].minTargets", "minTargets"),
    ("HK03 maxTargets 3", _edit_branch("EFF.HOL.HK03", maxTargets=3), f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0].maxTargets", "maxTargets"),
    ("HK03 maxTargets missing", _edit_branch("EFF.HOL.HK03", maxTargets=None), f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0].maxTargets", "maxTargets"),
    ("HK03 heal 5", _edit_step("EFF.HOL.HK03", 0, amount=5), f"{DOM}/EffectDef/EFF.HOL.HK03.branches", "공식 HOL 효과"),
    ("HK03 op Shield", _edit_step("EFF.HOL.HK03", 0, op="Shield"), f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0].steps[0].op", "승인된 단계 연산"),
    ("HK03 extra step field", _edit_step("EFF.HOL.HK03", 0, to="SelectedHealableAlly"),
     f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0].steps[0]", "필수·금지 필드"),
    ("HK03 limit", _edit_branch("EFF.HOL.HK03", limit="OncePerEntity"), f"{DOM}/EffectDef/EFF.HOL.HK03.branches[0]", "분기 객체 또는 필드"),
    ("HK03 extra branch", lambda t: by_id(t[DOM]["EffectDef"])["EFF.HOL.HK03"]["branches"].append(
        copy.deepcopy(COMPOSITE_EFFECTS["EFF.HOL.HK03"][0])), f"{DOM}/EffectDef/EFF.HOL.HK03.branches", "분기 1개"),
    ("HK03 as single Heal", lambda t: _set_effect(t, "EFF.HOL.HK03", _SINGLE_HEAL), f"{DOM}/EffectDef/EFF.HOL.HK03.kind", "공식 HOL 효과"),
    ("HK03 as F11 heal", _set_branches("EFF.HOL.HK03", _seq({"op": "Heal", "to": "SelectedHealableAlly", "amount": 4},
                                                            {"op": "Shield", "to": "SelectedHealableAlly", "amount": 1, "after": "Healed"})),
     f"{DOM}/EffectDef/EFF.HOL.HK03.branches", "공식 HOL 효과"),
    # F20 RK01~04
    ("RK02 maxCost 2", _edit_step("EFF.HOL.RK02", 0, maxCost=2), f"{DOM}/EffectDef/EFF.HOL.RK02.branches", "공식 HOL 효과"),
    ("RK02 maxCost missing", _edit_step("EFF.HOL.RK02", 0, maxCost=None), f"{DOM}/EffectDef/EFF.HOL.RK02.branches[0].steps[0].maxCost", "maxCost"),
    ("RK01 maxCost extra", _edit_step("EFF.HOL.RK01", 0, maxCost=1), f"{DOM}/EffectDef/EFF.HOL.RK01.branches[0].steps[0].maxCost", "maxCost"),
    ("RK04 filter swap", _edit_step("EFF.HOL.RK04", 0, candidateFilter="EligibleOriginal"), f"{DOM}/EffectDef/EFF.HOL.RK04.branches", "공식 HOL 효과"),
    ("RK01 unknown filter", _edit_step("EFF.HOL.RK01", 0, candidateFilter="AnyRevive"),
     f"{DOM}/EffectDef/EFF.HOL.RK01.branches[0].steps[0].candidateFilter", "candidateFilter"),
    ("RK03 shield 5", _edit_step("EFF.HOL.RK03", 0, onRevived=[{"op": "Shield", "amount": 5}]), f"{DOM}/EffectDef/EFF.HOL.RK03.branches", "공식 HOL 효과"),
    ("RK04 shield 4", _edit_step("EFF.HOL.RK04", 0, onRevived=[{"op": "Shield", "amount": 4}]), f"{DOM}/EffectDef/EFF.HOL.RK04.branches", "공식 HOL 효과"),
    ("RK03 onRevived target", _edit_step("EFF.HOL.RK03", 0, onRevived=[{"op": "Shield", "to": "SelectedAlly", "amount": 6}]),
     f"{DOM}/EffectDef/EFF.HOL.RK03.branches[0].steps[0].onRevived", "부활한 결과 개체"),
    ("RK03 onRevived heal", _edit_step("EFF.HOL.RK03", 0, onRevived=[{"op": "Heal", "amount": 6}]),
     f"{DOM}/EffectDef/EFF.HOL.RK03.branches[0].steps[0].onRevived", "부활한 결과 개체"),
    ("RK01 onRevived extra", _edit_step("EFF.HOL.RK01", 0, onRevived=[{"op": "Shield", "amount": 6}]), f"{DOM}/EffectDef/EFF.HOL.RK01.branches", "공식 HOL 효과"),
    ("RK01 op", _edit_step("EFF.HOL.RK01", 0, op="Summon"), f"{DOM}/EffectDef/EFF.HOL.RK01.branches[0].steps[0].op", "승인된 단계 연산"),
    ("RK01 as F19", _set_branches("EFF.HOL.RK01", COMPOSITE_EFFECTS["EFF.HOL.HK03"]), f"{DOM}/EffectDef/EFF.HOL.RK01.branches", "공식 HOL 효과"),
    ("RK01 card HandlerId", _edit_card("RD15_C_HOL_RK01", effectId="Revive"), f"{DOM}/CardDef/RD15_C_HOL_RK01.effectId", "공식 HOL 카드"),
    ("RK01 card effectIds", _edit_card("RD15_C_HOL_RK01", effectId=None, effectIds=["Revive", "EFF.HOL.RK03"]),
     f"{DOM}/CardDef/RD15_C_HOL_RK01.effectIds", "승인되지 않은 필드"),
    ("SK01 as composite", _set_branches("EFF.HOL.SK01", COMPOSITE_EFFECTS["EFF.HOL.HK03"]), f"{DOM}/EffectDef/EFF.HOL.SK01.kind", "공식 HOL 효과"),
    ("SK06 as single", lambda t: _set_effect(t, "EFF.HOL.SK06", _SINGLE_SHIELD), f"{DOM}/EffectDef/EFF.HOL.SK06.kind", "공식 HOL 효과"),
    # Exhaust (FIX-05)
    ("RK01 exhaust missing", _edit_card("RD15_C_HOL_RK01", exhaust=None), f"{DOM}/CardDef/RD15_C_HOL_RK01.exhaust", "exhaust"),
    ("SK04 exhaust missing", _edit_card("RD15_C_HOL_SK04", exhaust=None), f"{DOM}/CardDef/RD15_C_HOL_SK04.exhaust", "exhaust"),
    ("SK01 exhaust added", _edit_card("RD15_C_HOL_SK01", exhaust=True), f"{DOM}/CardDef/RD15_C_HOL_SK01.exhaust", "Exhaust"),
    ("NM01 exhaust added", _edit_card("RD15_C_HOL_NM01", exhaust=True), f"{DOM}/CardDef/RD15_C_HOL_NM01.exhaust", "Exhaust"),
    ("RK01 swap effect no exhaust", _edit_card("RD15_C_HOL_RK01", effectId="EFF.HOL.SK01", exhaust=None),
     f"{DOM}/CardDef/RD15_C_HOL_RK01.exhaust", "공식 HOL 카드"),
    ("SK01 card references RK01", _edit_card("RD15_C_HOL_SK01", effectId="EFF.HOL.RK01"),
     f"{DOM}/CardDef/RD15_C_HOL_SK01.exhaust", "EFF.HOL.RK01"),
    # 풀·시작 카드·도메인
    ("TOP card in class pool", lambda t: by_id(t[DOM]["PoolDef"])["POOL.CLASS.HOL"]["entries"].append("RD15_C_HOL_TP01"),
     f"{DOM}/PoolDef/POOL.CLASS.HOL.entries[32]", "TOP 카드"),
    ("start card duplicate", lambda t: t[DOM]["CardDef"].append({"id": "RD15_C_HOL_SS01", "displayName": "신성한 빛", "kind": "Skill",
                                                                "classId": "CLASS.HOL", "cost": 1, "effectId": "EFF.HOL.LIGHT"}),
     "", "RD15_C_HOL_SS01"),
    ("ally monster in cards-hol", lambda t: t[DOM].update({"AllyMonsterDef": [
        {"id": "RD15_M_HOL_NM01", "displayName": "이단 심판관", "kind": "Normal", "classId": "CLASS.HOL", "hp": 6, "atk": 4, "def": 0}]}),
     f"{DOM}/AllyMonsterDef:", "소유하지 않은 시트"),
]


class HolContractMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def run_edit(self, edit):
        tables = copy.deepcopy(self.base)
        edit(tables)
        return validate_tables(tables)

    def test_baseline_valid(self):
        self.assertTrue(self.run_edit(lambda t: None)["ok"])

    def test_rejections_report_exact_location_and_reason(self):
        for name, edit, prefix, fragment in REJECTIONS:
            with self.subTest(case=name):
                rep = self.run_edit(edit)
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, prefix, fragment), (name, prefix, fragment, rep["errors"]))

    def test_fix06_ownership_and_ability_checked_independently(self):
        # NEC 카드가 HOL 회복 효과 참조: 소유권 오류
        rep = self.run_edit(lambda t: by_id(t["cards-nec.xlsx"]["CardDef"])["RD15_C_NEC_SK01"].update({"effectId": "EFF.HOL.HK02"}))
        self.assertTrue(has_error(rep, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "'EFF.HOL.HK02'는 CLASS.HOL 카드만"), rep["errors"])

        # NEC 소유 효과로 CombatHeal 우회 (단일 Heal, F19 단계): 능력 권한 오류
        for row in (_SINGLE_HEAL, {"kind": "Composite", "branches": COMPOSITE_EFFECTS["EFF.HOL.HK03"]},
                    {"kind": "Composite", "branches": COMPOSITE_EFFECTS["EFF.HOL.HK01"]}):
            with self.subTest(row=row):
                rep = self.run_edit(lambda t, row=row: _set_nec(t, "EFF.NEC.SK01", row))
                self.assertTrue(has_error(rep, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "전용 능력 CombatHeal"), rep["errors"])

        # NEC 소유 효과로 Revive 우회 (F20 단계): 능력 권한 오류
        rep = self.run_edit(lambda t: _set_nec(t, "EFF.NEC.SK01", {"kind": "Composite", "branches": COMPOSITE_EFFECTS["EFF.HOL.RK03"]}))
        self.assertTrue(has_error(rep, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "전용 능력 Revive", "CLASS.HOL 카드만"), rep["errors"])

        # NEU 카드: Revive 단계 불가, CombatHeal 단계는 허용(능력)이지만 HOL 소유 효과 참조는 소유권으로 거부
        def neu(t, effect_id):
            by_id(t["cards-nec.xlsx"]["CardDef"])["RD15_C_NEC_SK01"].update({"classId": "CLASS.NEU", "effectId": effect_id})
        rep_rev = self.run_edit(lambda t: (_set_nec(t, "EFF.NEC.SK01", {"kind": "Composite", "branches": COMPOSITE_EFFECTS["EFF.HOL.RK01"]}),
                                           neu(t, "EFF.NEC.SK01")))
        self.assertTrue(has_error(rep_rev, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "전용 능력 Revive"), rep_rev["errors"])
        rep_heal = self.run_edit(lambda t: neu(t, "EFF.HOL.HK02"))
        self.assertTrue(has_error(rep_heal, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "'EFF.HOL.HK02'는 CLASS.HOL 카드만"), rep_heal["errors"])
        self.assertFalse(has_error(rep_heal, "cards-nec.xlsx/CardDef/RD15_C_NEC_SK01.effectId", "전용 능력 CombatHeal"), rep_heal["errors"])

        # ELE 카드가 HOL 전용 효과 참조
        rep = self.run_edit(lambda t: by_id(t["cards-ele.xlsx"]["CardDef"])["RD15_C_ELE_SK01"].update({"effectId": "EFF.HOL.SK01"}))
        self.assertTrue(has_error(rep, "cards-ele.xlsx/CardDef/RD15_C_ELE_SK01.effectId", "'EFF.HOL.SK01'는 CLASS.HOL 카드만"), rep["errors"])

    def test_f11_f19_f20_are_skill_only_effects(self):
        for eid in ("EFF.HOL.HK01", "EFF.HOL.HK03", "EFF.HOL.RK01"):
            with self.subTest(effect=eid):
                rep = self.run_edit(lambda t, eid=eid: by_id(t["monsters-ele.xlsx"]["AllyMonsterDef"])["RD15_M_ELE_NM01"].update({"effectId": eid}))
                self.assertTrue(has_error(rep, "monsters-ele.xlsx/AllyMonsterDef/RD15_M_ELE_NM01.effectId", "스킬 카드의 effectId 단독"), rep["errors"])
                rep_m = self.run_edit(lambda t, eid=eid: by_id(t[DOM]["CardDef"])["RD15_C_HOL_NM01"].update({"effectId": eid}))
                self.assertTrue(has_error(rep_m, f"{DOM}/CardDef/RD15_C_HOL_NM01.effectId", "스킬 카드의 effectId 단독"), rep_m["errors"])


def _set_nec(t, eid, row):
    effects = t["cards-nec.xlsx"]["EffectDef"]
    i = [r["id"] for r in effects].index(eid)
    effects[i] = {"id": eid, "displayName": effects[i]["displayName"], **copy.deepcopy(row)}


if __name__ == "__main__":
    unittest.main()
