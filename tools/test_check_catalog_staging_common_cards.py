#!/usr/bin/env python3
"""IMP-039E (#195) 공용 카드·저주 staging 계약과 RD-18 §6.10 (D-1 F1 공식 ID 확장, D-2 F11 G22 형태·F22, D-3 사용 불가 저주, FIX-01~09) 테스트.

기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득)과 RD-15 R4-A·R4-B·R4-C, RD-21 PACKAGE-03(효과·수치·Exhaust·Ethereal)에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp039eCommonCurseCardDataContractTests.cs와 같다.
정적 데이터 계약만 검사한다. 공통 스킬·저주의 실제 실행(버프 수명, 순차 처리, 회수, Crystal 예약, 저주 피해·OnDraw·무작위 소멸)은 후속 런타임 책임이다.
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
import trap_catalog_rules as traps  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
COMMON = STAGING / "cards-common.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "cards-common.xlsx"

MONSTER_CODES = ["G10", "G11", "G09", "G25", "G26", "G12", "G01"]
SKILL_CODES = ["G02", "G03", "G04", "G05", "G06", "G07", "G08", "G13", "G14", "G15", "G16", "G17", "G18", "G19", "G22", "G23"]
CURSE_IDS = ["CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005"]
EXHAUST_IDS = {"RD15_C_G08", "RD15_C_G23", "CUR_001", "CUR_003", "CUR_005"}
ETHEREAL_IDS = {"CUR_002", "CUR_004"}


def _single(kind, scope, amount=None, trigger="CardPlayConfirmed", **extra):
    row = {"kind": kind, "applicationMode": "Grant"}
    if amount is not None:
        row["amount"] = amount
    row.update({"triggerEvent": trigger, "targetScope": scope, **extra})
    return row


# RD-15 R4-B·R4-C 단일 효과 15종 (id·displayName 제외 전체 필드)
SINGLE_EFFECTS = {
    "EFF.COM.G02": _single("Damage", "EnemyOne", 5, sourceFilter="SkillDamageFormula"),
    "EFF.COM.G03": _single("Damage", "AllEnemyMonsters", 2, sourceFilter="SkillDamageFormula"),
    "EFF.COM.G04": _single("Shield", "AllyOne", 6, sourceFilter="ShieldAbsorbAndExpire"),
    "EFF.COM.G06": _single("RemoveStatus", "SelectedAllyWithStatus", sourceFilter="RemoveAllStacks", statusId="STATUS_POISON"),
    "EFF.COM.G07": _single("Draw", "PlayerHand", 2),
    "EFF.COM.G08": _single("CrystalGain", "NextPlayerTurnCrystal", 1),
    "EFF.COM.G14": _single("RemoveStatus", "SelectedAllyWithStatus", sourceFilter="RemoveAllStacks", statusId="STATUS_BURN"),
    "EFF.COM.G16": _single("ApplyStatus", "EnemyOne", 2, statusId="STATUS_WEAK"),
    "EFF.COM.G17": _single("ApplyStatus", "EnemyOne", 1, statusId="STATUS_VULNERABLE"),
    "EFF.COM.G18": _single("Shield", "AllLivingAllyMonsters", 3, sourceFilter="ShieldAbsorbAndExpire"),
    "EFF.CUR_001": _single("Damage", "Player", 1, sourceFilter="CurseDamageShieldable"),
    "EFF.CUR_002": _single("ApplyStatus", "Player", 2, trigger="OnDraw", sourceFilter="ActualHandDrawOnly", statusId="STATUS_BURN"),
    "EFF.CUR_003": _single("ApplyStatus", "AllyOne", 2, statusId="STATUS_WEAK"),
    "EFF.CUR_004": _single("Damage", "Player", 3, trigger="OnDraw", sourceFilter="CurseDamageShieldable"),
    "EFF.CUR_005": _single("Exhaust", "RandomOtherEligibleHandCardByIdAsc", 1, sourceFilter="EligibleHandExhaustRequireAtLeastOne"),
}


def _seq(first: dict, second: dict) -> list:
    return [{"target": "PreSelectedSequence", "when": {}, "steps": [first, second]}]


def _f1(op: str, duration: str) -> list:
    return [{"target": "SelectedLivingAlly", "when": {}, "steps": [{"op": op, "amount": 2, "duration": duration}],
             "limit": "ActiveSameDefinition"}]


COMPOSITE_EFFECTS = {
    "EFF.COM.G05": _f1("AllyAtkAdd", "NextRoundEnd"),
    "EFF.COM.G19": _f1("DefAdd", "RoundEnd"),
    "EFF.COM.G13": _seq({"op": "Damage", "to": "SelectedEnemy", "amount": 2, "mode": "SkillDamageFormula"},
                        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BURN", "amount": 1, "after": "Survived"}),
    "EFF.COM.G15": _seq({"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BIND", "amount": 1},
                        {"op": "Shield", "to": "SelectedAlly", "amount": 2}),
    "EFF.COM.G22": _seq({"op": "Discard", "to": "SelectedHandCard", "cardFilter": "CommonNonMonsterSkillCard"},
                        {"op": "Draw", "to": "Player", "amount": 2}),
    "EFF.COM.G23": [{"target": "SelectedDiscardCommonSkill", "when": {},
                     "steps": [{"op": "MoveToHand", "cardFilter": "CommonNonMonsterSkillCard"}]}],
}


def appendix_common_cards() -> dict[str, dict]:
    cards = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 1.") or not (raw.startswith("| `RD15_C_G") or raw.startswith("| `CUR_")):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        cards[cols[0].strip("`")] = {"name": cols[1], "classId": cols[2], "kind": cols[3], "cost": int(cols[4]),
                                     "ref": cols[5].strip("`"), "pool": cols[6]}
    return cards


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class CommonWorkbookContractTests(unittest.TestCase):
    def test_28_cards_and_pool_common_match_rd18_appendix_exhaust_5_ethereal_2(self):
        official = appendix_common_cards()
        self.assertEqual(len(official), 28)
        wb = read_rows(COMMON)
        self.assertEqual(set(wb), {"CardDef", "EffectDef", "PoolDef"})
        # 함정 4종은 test_trap_catalog_rules.py가 대조한다 (IMP-093)
        cards = {k: v for k, v in by_id(wb["CardDef"]).items() if not traps.is_trap_card_id(k)}
        effects = {k: v for k, v in by_id(wb["EffectDef"]).items() if not traps.is_trap_effect_id(k)}
        pools = by_id(wb["PoolDef"])
        self.assertEqual((len(cards), len(effects), len(pools)), (28, 21, 1))
        self.assertEqual(len(wb["CardDef"]) + len(wb["EffectDef"]) + len(wb["PoolDef"]), 50 + 8)
        self.assertEqual(set(cards), set(official))
        for cid, card in cards.items():
            exp = official[cid]
            self.assertEqual(card["displayName"], exp["name"], cid)
            self.assertEqual(card["kind"], exp["kind"], cid)
            self.assertEqual(card["classId"], exp["classId"], cid)
            self.assertEqual(card["cost"], exp["cost"], cid)
            self.assertNotIn("effectIds", card, cid)
            self.assertNotIn("echo", card, cid)
            self.assertEqual(card.get("exhaust") is True, cid in EXHAUST_IDS, cid)
            self.assertEqual(card.get("ethereal") is True, cid in ETHEREAL_IDS, cid)
            if exp["kind"] == "Monster":
                self.assertEqual(card["monsterId"], exp["ref"], cid)
                self.assertNotIn("effectId", card, cid)
            else:
                self.assertEqual(card["effectId"], exp["ref"], cid)
                self.assertNotIn("monsterId", card, cid)
        self.assertEqual(sum(1 for c in cards.values() if c["kind"] == "Monster"), 7)
        self.assertEqual(sum(1 for c in cards.values() if c["kind"] == "Skill"), 16)
        self.assertEqual(sum(1 for c in cards.values() if c["kind"] == "Curse"), 5)
        self.assertEqual({c for c, r in cards.items() if r.get("exhaust") is True}, EXHAUST_IDS)
        self.assertEqual({c for c, r in cards.items() if r.get("ethereal") is True}, ETHEREAL_IDS)

        pool = pools["POOL.COMMON"]
        self.assertEqual(pool["kind"], "Card")
        entries = [c for c in pool["entries"] if not traps.is_trap_card_id(c)]
        self.assertEqual(entries, [f"RD15_C_{c}" for c in MONSTER_CODES + SKILL_CODES])
        self.assertEqual(set(entries), {c for c, e in official.items() if e["pool"] == "공통 보스·상점"})

    def test_21_effects_match_official_single_f1_f11_f22_contracts(self):
        effects = {k: v for k, v in by_id(read_rows(COMMON)["EffectDef"]).items() if not traps.is_trap_effect_id(k)}
        self.assertEqual(set(effects), set(SINGLE_EFFECTS) | set(COMPOSITE_EFFECTS))
        for eid, spec in SINGLE_EFFECTS.items():
            self.assertEqual(effects[eid], {"id": eid, "displayName": effects[eid]["displayName"], **spec}, eid)
        for eid, branches in COMPOSITE_EFFECTS.items():
            row = effects[eid]
            self.assertEqual(set(row), {"id", "displayName", "kind", "branches"}, eid)
            self.assertEqual(row["kind"], "Composite", eid)
            self.assertEqual(json.dumps(row["branches"], sort_keys=True), json.dumps(branches, sort_keys=True), eid)
        families = {eid: staging.composite_family(b) for eid, b in COMPOSITE_EFFECTS.items()}
        self.assertEqual(families, {"EFF.COM.G05": None, "EFF.COM.G19": None, "EFF.COM.G13": "F11",
                                    "EFF.COM.G15": "F11", "EFF.COM.G22": "F11", "EFF.COM.G23": "F22"})
        self.assertIn("F22", staging.SKILL_ONLY_COMPOSITE_FAMILIES)

    def test_existing_start_common_skills_preserved(self):
        classes = read_rows(STAGING / "classes.xlsx")
        cards = by_id(classes["CardDef"])
        self.assertEqual([cards[f"RD15_C_COM_SS0{i}"]["effectId"] for i in (1, 2, 3)],
                         ["EFF.DAMAGE.BASE3", "EFF.SHIELD.ALLY4", "EFF.ATK.ROUND1"])
        self.assertEqual(by_id(classes["EffectDef"])["EFF.ATK.ROUND1"]["branches"], [
            {"target": "SelectedLivingAlly", "when": {}, "steps": [{"op": "AllyAtkAdd", "amount": 1, "duration": "RoundEnd"}],
             "limit": "ActiveSameDefinition"}])

    def test_staging_alone_pending_15_resolved_44_and_full_pending_7_resolved_836(self):
        alone = staging.validate_workbooks([COMMON])
        self.assertTrue(alone["ok"], alone["errors"])
        by_kind = {}
        for p in alone["pending_external_references"]:
            key = (p["field"].rsplit(".", 1)[-1].split("[")[0], p["owner_domain"])
            by_kind[key] = by_kind.get(key, 0) + 1
        self.assertEqual(by_kind, {("monsterId", "monsters-common.xlsx"): 7, ("statusId", "statuses-buffs.xlsx"): 8 + 2})
        self.assertEqual(alone["resolved_internal_references"], 44 + 8)  # IMP-093: +함정 4+4, 카드→효과 21 + 풀→카드 23
        self.assertEqual(alone["table_counts"], {"CardDef": 32, "EffectDef": 25, "PoolDef": 1})

        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        # IMP-040E: 공통 몬스터 7건(MONSTER_CODES)이 monsters-common.xlsx로 해소되어 보류 0건 (CUR_001 포함 보류 없음)
        self.assertEqual(full["pending_external_references"], [])
        # 783 기준 + CUR_001 해소 1 + 신규 내부 44 + 상태 8 = 836 (신규 참조 59 = 해소 52 + 보류 7)
        # IMP-040E: 836 + 공통 몬스터 7 + 특성 참조 4 = 847, IMP-041A: +11 +8 = 866, IMP-041B: +9 +8 = 883
        self.assertEqual(full["resolved_internal_references"], 783 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041C: +66 = 949, IMP-043B: +49 = 998, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        counts = full["table_counts"]
        self.assertEqual((counts["CardDef"], counts["AllyMonsterDef"], counts["EffectDef"], counts["PoolDef"]), (192, 93 + 7, 183 + 4 + 6 + 2 + 10, 16))
        self.assertEqual(sum(counts.values()), 517 + 11 + 26 + 12 + 25 + 53 + 20)  # IMP-041A: 26, IMP-041B: 12, IMP-041C: 25, IMP-043B: 53


def _set_effect(t, eid, row):
    effects = t[DOM]["EffectDef"]
    i = [r["id"] for r in effects].index(eid)
    effects[i] = {"id": eid, "displayName": effects[i]["displayName"], **copy.deepcopy(row)}


def _set_branches(eid, branches):
    return lambda t: _set_effect(t, eid, {"kind": "Composite", "branches": copy.deepcopy(branches)})


def _edit(table, rid, dom=DOM, **changes):
    def edit(t):
        row = by_id(t[dom][table])[rid]
        for k, v in changes.items():
            if v is None:
                row.pop(k, None)
            else:
                row[k] = v
    return edit


def _edit_step(eid, j, **changes):
    def edit(t):
        step = by_id(t[DOM]["EffectDef"])[eid]["branches"][0]["steps"][j]
        for k, v in changes.items():
            if v is None:
                step.pop(k, None)
            else:
                step[k] = v
    return edit


def _swap_steps(eid):
    def edit(t):
        steps = by_id(t[DOM]["EffectDef"])[eid]["branches"][0]["steps"]
        steps.reverse()
    return edit


def _pool_append(pool_id, entry, dom=DOM):
    return lambda t: by_id(t[dom]["PoolDef"])[pool_id]["entries"].append(entry)


def _add_card(row):
    return lambda t: t[DOM]["CardDef"].append(dict(row))


def _both(*edits):
    def edit(t):
        for e in edits:
            e(t)
    return edit


CARD = f"{DOM}/CardDef"
EFF = f"{DOM}/EffectDef"
POOL = f"{DOM}/PoolDef/POOL.COMMON"
G22_STEP1 = {"op": "Discard", "to": "SelectedHandCard", "cardFilter": "CommonNonMonsterSkillCard"}
G22_STEP2 = {"op": "Draw", "to": "Player", "amount": 2}

# (설명, 편집, 오류 접두사, 오류 문구 조각). 각 사례는 정확한 파일/테이블/ID.필드와 원인을 기대한다. C# 표와 같다.
REJECTIONS = [
    # FIX-04 공식 카드 고정
    ("card cost", _edit("CardDef", "RD15_C_G02", cost=1), f"{CARD}/RD15_C_G02.cost", "공식 공용·저주 카드"),
    ("card name", _edit("CardDef", "RD15_C_G10", displayName="교대병"), f"{CARD}/RD15_C_G10.displayName", "공식 공용·저주 카드"),
    ("monster ref", _edit("CardDef", "RD15_C_G01", monsterId="RD15_M_G09"), f"{CARD}/RD15_C_G01.monsterId", "공식 공용·저주 카드"),
    ("skill effect swap", _edit("CardDef", "RD15_C_G02", effectId="EFF.COM.G03"), f"{CARD}/RD15_C_G02.effectId", "공식 공용·저주 카드"),
    ("unknown G card", _add_card({"id": "RD15_C_G27", "displayName": "임의", "kind": "Skill", "classId": "COM", "cost": 1, "effectId": "EFF.COM.G02"}),
     f"{CARD}/RD15_C_G27.id", "공식 공용·저주 카드 28종"),
    ("unknown curse", _add_card({"id": "CUR_006", "displayName": "임의", "kind": "Curse", "classId": "CUR", "cost": 1, "effectId": "EFF.CUR_001", "exhaust": True}),
     f"{CARD}/CUR_006.id", "공식 공용·저주 카드 28종"),
    ("forbidden G20", _add_card({"id": "RD15_C_G20", "displayName": "보류", "kind": "Skill", "classId": "COM", "cost": 1, "effectId": "EFF.COM.G02"}),
     f"{CARD}/RD15_C_G20", "금지 ID"),
    ("monster echo", _edit("CardDef", "RD15_C_G10", echo=True), f"{CARD}/RD15_C_G10.echo", "승인되지 않은 필드"),
    ("skill echo", _edit("CardDef", "RD15_C_G07", echo=True), f"{CARD}/RD15_C_G07.echo", "승인되지 않은 필드"),
    ("skill monsterId", _edit("CardDef", "RD15_C_G07", monsterId="RD15_M_G10"), f"{CARD}/RD15_C_G07.monsterId", "Monster 카드 전용"),
    ("curse monsterId", _edit("CardDef", "CUR_003", monsterId="RD15_M_G10"), f"{CARD}/CUR_003.monsterId", "Monster 카드 전용"),
    # FIX-02 종류·소유
    ("curse class COM", _edit("CardDef", "CUR_003", classId="COM"), f"{CARD}/CUR_003.classId", "Curse"),
    ("skill class CUR", _edit("CardDef", "RD15_C_G07", classId="CUR"), f"{CARD}/RD15_C_G07.classId", "Curse"),
    ("curse kind Skill", _edit("CardDef", "CUR_003", kind="Skill"), f"{CARD}/CUR_003.kind", "Curse"),
    ("unknown kind", _edit("CardDef", "RD15_C_G07", kind="Power"), f"{CARD}/RD15_C_G07.kind", "Monster/Skill/Curse"),
    ("curse effectId missing", _edit("CardDef", "CUR_003", effectId=None), f"{CARD}/CUR_003.effectId", "Curse"),
    ("curse effectIds", _edit("CardDef", "CUR_003", effectId=None, effectIds=["Execute", "EFF.CUR_003"]), f"{CARD}/CUR_003.effectIds", "Curse"),
    ("curse handler", _edit("CardDef", "CUR_001", effectId="CreateBattleCurse"), f"{CARD}/CUR_001.effectId", "HandlerId"),
    # D-3 사용 불가 저주 결합
    ("unplayable cost 1", _edit("CardDef", "CUR_002", cost=1), f"{CARD}/CUR_002.cost", "공식 공용·저주 카드"),
    ("unplayable ethereal missing", _edit("CardDef", "CUR_004", ethereal=None), f"{CARD}/CUR_004.ethereal", "ethereal"),
    ("unplayable exhaust", _edit("CardDef", "CUR_004", exhaust=True), f"{CARD}/CUR_004.exhaust", "Exhaust"),
    ("playable ethereal", _edit("CardDef", "CUR_001", ethereal=True), f"{CARD}/CUR_001.ethereal", "Ethereal"),
    ("playable cost 0", _edit("CardDef", "CUR_005", cost=0), f"{CARD}/CUR_005.cost", "공식 공용·저주 카드"),
    ("onDraw trigger swap", _edit("EffectDef", "EFF.CUR_004", triggerEvent="CardPlayConfirmed"), f"{EFF}/EFF.CUR_004.triggerEvent", "공식 공용·저주 효과"),
    ("playable trigger OnDraw", _edit("EffectDef", "EFF.CUR_001", triggerEvent="OnDraw"), f"{EFF}/EFF.CUR_001.triggerEvent", "공식 공용·저주 효과"),
    # FIX-04 Exhaust 정확히 5종
    ("G08 exhaust missing", _edit("CardDef", "RD15_C_G08", exhaust=None), f"{CARD}/RD15_C_G08.exhaust", "exhaust"),
    ("G23 exhaust missing", _edit("CardDef", "RD15_C_G23", exhaust=None), f"{CARD}/RD15_C_G23.exhaust", "exhaust"),
    ("CUR_005 exhaust missing", _edit("CardDef", "CUR_005", exhaust=None), f"{CARD}/CUR_005.exhaust", "exhaust"),
    ("G07 exhaust added", _edit("CardDef", "RD15_C_G07", exhaust=True), f"{CARD}/RD15_C_G07.exhaust", "Exhaust"),
    ("G10 exhaust added", _edit("CardDef", "RD15_C_G10", exhaust=True), f"{CARD}/RD15_C_G10.exhaust", "Exhaust"),
    ("G07 references G23 no exhaust", _edit("CardDef", "RD15_C_G07", effectId="EFF.COM.G23"), f"{CARD}/RD15_C_G07.exhaust", "EFF.COM.G23"),
    # FIX-04 공식 효과 고정
    ("single amount", _edit("EffectDef", "EFF.COM.G02", amount=7), f"{EFF}/EFF.COM.G02.amount", "공식 공용·저주 효과"),
    ("G03 boss scope", _edit("EffectDef", "EFF.COM.G03", targetScope="AllEnemies"), f"{EFF}/EFF.COM.G03.targetScope", "공식 공용·저주 효과"),
    ("G06 status swap", _edit("EffectDef", "EFF.COM.G06", statusId="STATUS_BURN"), f"{EFF}/EFF.COM.G06.statusId", "공식 공용·저주 효과"),
    ("G08 immediate crystal", _edit("EffectDef", "EFF.COM.G08", targetScope="PlayerCurrentTurnCrystal"), f"{EFF}/EFF.COM.G08.targetScope", "공식 공용·저주 효과"),
    ("G16 weak 1", _edit("EffectDef", "EFF.COM.G16", amount=1), f"{EFF}/EFF.COM.G16.amount", "공식 공용·저주 효과"),
    ("G18 extra field", _edit("EffectDef", "EFF.COM.G18", statusId="STATUS_SHIELD"), f"{EFF}/EFF.COM.G18.statusId", "승인되지 않은 필드"),
    ("CUR_004 filter", _edit("EffectDef", "EFF.CUR_004", sourceFilter="ActualHandDrawOnly"), f"{EFF}/EFF.CUR_004.sourceFilter", "공식 공용·저주 효과"),
    ("CUR_005 scope", _edit("EffectDef", "EFF.CUR_005", targetScope="SelectedHandCard"), f"{EFF}/EFF.CUR_005.targetScope", "공식 공용·저주 효과"),
    ("unknown COM effect", lambda t: t[DOM]["EffectDef"].append({"id": "EFF.COM.G27", "displayName": "임의", **SINGLE_EFFECTS["EFF.COM.G02"]}),
     f"{EFF}/EFF.COM.G27.id", "공식 공용·저주 효과 21종"),
    ("single as composite", _set_branches("EFF.COM.G02", COMPOSITE_EFFECTS["EFF.COM.G13"]), f"{EFF}/EFF.COM.G02.kind", "공식 공용·저주 효과"),
    ("composite as single", lambda t: _set_effect(t, "EFF.COM.G13", SINGLE_EFFECTS["EFF.COM.G02"]), f"{EFF}/EFF.COM.G13.kind", "공식 공용·저주 효과"),
    # D-1 F1 공식 ID 확장
    ("G05 duration RoundEnd", _edit_step("EFF.COM.G05", 0, duration="RoundEnd"), f"{EFF}/EFF.COM.G05.branches[0].steps[0].duration", "능력치 강화 수명"),
    ("G05 as DefAdd", _edit_step("EFF.COM.G05", 0, op="DefAdd"), f"{EFF}/EFF.COM.G05.branches[0].steps", "효과 단계와 순서"),
    ("G19 as AllyAtkAdd", _edit_step("EFF.COM.G19", 0, op="AllyAtkAdd"), f"{EFF}/EFF.COM.G19.branches[0].steps", "효과 단계와 순서"),
    ("G19 NextRoundEnd", _edit_step("EFF.COM.G19", 0, duration="NextRoundEnd"), f"{EFF}/EFF.COM.G19.branches[0].steps[0].duration", "능력치 강화 수명"),
    ("G05 limit missing", lambda t: by_id(t[DOM]["EffectDef"])["EFF.COM.G05"]["branches"][0].pop("limit"),
     f"{EFF}/EFF.COM.G05.branches[0].limit", "분기 적용 한도"),
    ("G05 amount 3", _edit_step("EFF.COM.G05", 0, amount=3), f"{EFF}/EFF.COM.G05.branches", "공식 공용·저주 효과"),
    # F1 기존 효과 누수 차단: ROUND1이 G05·G19 형태를 빌릴 수 없다
    ("ROUND1 NextRoundEnd", lambda t: by_id(t["classes.xlsx"]["EffectDef"])["EFF.ATK.ROUND1"]["branches"][0]["steps"][0].update({"duration": "NextRoundEnd"}),
     "classes.xlsx/EffectDef/EFF.ATK.ROUND1.branches[0].steps[0].duration", "능력치 강화 수명"),
    ("ROUND1 DefAdd", lambda t: by_id(t["classes.xlsx"]["EffectDef"])["EFF.ATK.ROUND1"]["branches"][0]["steps"][0].update({"op": "DefAdd"}),
     "classes.xlsx/EffectDef/EFF.ATK.ROUND1.branches[0].steps", "효과 단계와 순서"),
    # D-2 F11 G13·G15 고정, G22 신규 형태
    ("G13 damage 3", _edit_step("EFF.COM.G13", 0, amount=3), f"{EFF}/EFF.COM.G13.branches", "공식 공용·저주 효과"),
    ("G13 burn 2", _edit_step("EFF.COM.G13", 1, amount=2), f"{EFF}/EFF.COM.G13.branches", "공식 공용·저주 효과"),
    ("G13 after missing", _edit_step("EFF.COM.G13", 1, after=None), f"{EFF}/EFF.COM.G13.branches[0].steps[1]", "필수·금지 필드"),
    ("G15 shield 3", _edit_step("EFF.COM.G15", 1, amount=3), f"{EFF}/EFF.COM.G15.branches", "공식 공용·저주 효과"),
    ("G15 order swap", _swap_steps("EFF.COM.G15"), f"{EFF}/EFF.COM.G15.branches[0].steps", "승인된 순차 효과 형태"),
    ("G22 order swap", _swap_steps("EFF.COM.G22"), f"{EFF}/EFF.COM.G22.branches[0].steps", "승인된 순차 효과 형태"),
    ("G22 filter", _edit_step("EFF.COM.G22", 0, cardFilter="AnyHandCard"), f"{EFF}/EFF.COM.G22.branches[0].steps[0].cardFilter", "CommonNonMonsterSkillCard"),
    ("G22 draw 3", _edit_step("EFF.COM.G22", 1, amount=3), f"{EFF}/EFF.COM.G22.branches", "공식 공용·저주 효과"),
    ("G22 extra step field", _edit_step("EFF.COM.G22", 0, amount=1), f"{EFF}/EFF.COM.G22.branches[0].steps[0]", "필수·금지 필드"),
    ("G22 limit", lambda t: by_id(t[DOM]["EffectDef"])["EFF.COM.G22"]["branches"][0].update({"limit": "ActiveSameDefinition"}),
     f"{EFF}/EFF.COM.G22.branches[0].limit", "분기 적용 한도"),
    ("G22 shape on other effect", _set_branches("EFF.COM.G15", _seq(G22_STEP1, G22_STEP2)), f"{EFF}/EFF.COM.G15.branches[0].steps", "EFF.COM.G22 전용"),
    # D-2 F22 G23
    ("G23 filter", _edit_step("EFF.COM.G23", 0, cardFilter="OriginalMonsterCard"), f"{EFF}/EFF.COM.G23.branches[0].steps[0].cardFilter", "CommonNonMonsterSkillCard"),
    ("G23 op", _edit_step("EFF.COM.G23", 0, op="Draw"), f"{EFF}/EFF.COM.G23.branches[0].steps[0].op", "승인된 단계 연산"),
    ("G23 extra step field", _edit_step("EFF.COM.G23", 0, amount=1), f"{EFF}/EFF.COM.G23.branches[0].steps[0]", "필수·금지 필드"),
    ("G23 extra branch", lambda t: by_id(t[DOM]["EffectDef"])["EFF.COM.G23"]["branches"].append(copy.deepcopy(COMPOSITE_EFFECTS["EFF.COM.G23"][0])),
     f"{EFF}/EFF.COM.G23.branches", "분기 1개"),
    ("G23 limit", lambda t: by_id(t[DOM]["EffectDef"])["EFF.COM.G23"]["branches"][0].update({"limit": "OncePerEntity"}),
     f"{EFF}/EFF.COM.G23.branches[0]", "분기 객체 또는 필드"),
    ("G23 root limit", _edit("EffectDef", "EFF.COM.G23", limitScope="Round"), f"{EFF}/EFF.COM.G23.limitScope", "허용되지 않는 필드"),
    ("F22 on other effect", _set_branches("EFF.COM.G22", COMPOSITE_EFFECTS["EFF.COM.G23"]), f"{EFF}/EFF.COM.G22.branches", "EFF.COM.G23 전용"),
    ("G23 as F7", _set_branches("EFF.COM.G23", [{"target": "SelectedDiscardCard", "when": {}, "steps": [{"op": "MoveToHand", "cardFilter": "OriginalMonsterCard"}]}]),
     f"{EFF}/EFF.COM.G23.branches", "공식 공용·저주 효과"),
    # FIX-03 풀
    ("curse in POOL.COMMON", _pool_append("POOL.COMMON", "CUR_002"), f"{POOL}.entries[27]", "저주"),
    ("start skill in POOL.COMMON", _pool_append("POOL.COMMON", "RD15_C_COM_SS01"), f"{POOL}.entries", "공식 공통 획득 카드 27종"),
    ("POOL.COMMON missing entry", lambda t: by_id(t[DOM]["PoolDef"])["POOL.COMMON"]["entries"].pop(), f"{POOL}.entries", "공식 공통 획득 카드 27종"),
    ("POOL.COMMON duplicate", _pool_append("POOL.COMMON", "RD15_C_G02"), f"{POOL}.entries[27]", "중복"),
    ("POOL.COMMON forbidden", _pool_append("POOL.COMMON", "RD15_C_G21"), f"{POOL}.entries[27]", "금지 ID"),
    ("class card in POOL.COMMON", _pool_append("POOL.COMMON", "RD15_C_HOL_SK01"), f"{POOL}.entries[27]", "COM 카드가 아닙니다"),
    ("curse in class pool", _pool_append("POOL.CLASS.HOL", "CUR_003", dom="cards-hol.xlsx"), "cards-hol.xlsx/PoolDef/POOL.CLASS.HOL.entries[32]", "저주"),
    ("curse in start pool", _pool_append("POOL.START.NEC", "CUR_002", dom="classes.xlsx"), "classes.xlsx/PoolDef/POOL.START.NEC.entries", "저주"),
    # FIX-01 curseCardId 무결성
    ("relic curse -> skill", _both(lambda t: by_id(t["relics.xlsx"]["EffectDef"])["EFF.RELIC.B03"].update({"curseCardId": "RD15_C_G02"})),
     "relics.xlsx/EffectDef/EFF.RELIC.B03.curseCardId", "CUR_001"),
    ("relic curse -> CUR_002", _both(lambda t: by_id(t["relics.xlsx"]["EffectDef"])["EFF.RELIC.B03"].update({"curseCardId": "CUR_002"})),
     "relics.xlsx/EffectDef/EFF.RELIC.B03.curseCardId", "CUR_001"),
    ("CUR_001 not curse", _edit("CardDef", "CUR_001", kind="Skill", classId="COM"), "relics.xlsx/EffectDef/EFF.RELIC.B03.curseCardId", "저주 카드"),
    # FIX-05 COM/CUR 권한
    ("COM card handler", _edit("CardDef", "RD15_C_G07", effectId="Execute"), f"{CARD}/RD15_C_G07.effectId", "HandlerId"),
    ("COM card sacrifice list", _edit("CardDef", "RD15_C_G07", effectId=None, effectIds=["Sacrifice", "EFF.COM.G07"]), f"{CARD}/RD15_C_G07.effectIds[0]", "Sacrifice"),
    ("COM card class effect", _edit("CardDef", "RD15_C_G07", effectId="EFF.NEC.SK02"), f"{CARD}/RD15_C_G07.effectId", "CLASS.NEC 카드만"),
    ("COM card monster trait", _edit("CardDef", "RD15_C_G07", effectId="EFF.MON.NEC.NM05"), f"{CARD}/RD15_C_G07.effectId", "몬스터"),
    ("COM card heal ability", _both(_edit("CardDef", "RD15_C_G07", effectId="EFF.COM.G07"),
                                    lambda t: _set_effect(t, "EFF.COM.G07", {**SINGLE_EFFECTS["EFF.COM.G07"], "kind": "Heal"})),
     f"{CARD}/RD15_C_G07.effectId", "CombatHeal"),
    ("COM poison grant", lambda t: _set_effect(t, "EFF.COM.G16", {**SINGLE_EFFECTS["EFF.COM.G16"], "statusId": "STATUS_POISON"}),
     f"{CARD}/RD15_C_G16.effectId", "Poison"),
    ("COM token", lambda t: _set_effect(t, "EFF.COM.G07", {"kind": "CreateToken", "applicationMode": "Grant", "amount": 1,
                                                           "triggerEvent": "CardPlayConfirmed", "targetScope": "AllySlots", "tokenId": "RD15_M_NEC_TK01"}),
     f"{CARD}/RD15_C_G07.effectId", "토큰"),
    ("class card uses COM effect", _edit("CardDef", "RD15_C_HOL_SK01", effectId="EFF.COM.G02", dom="cards-hol.xlsx"),
     "cards-hol.xlsx/CardDef/RD15_C_HOL_SK01.effectId", "'EFF.COM.G02'는 COM 카드만"),
    ("COM card uses curse effect", _edit("CardDef", "RD15_C_G07", effectId="EFF.CUR_003"), f"{CARD}/RD15_C_G07.effectId", "'EFF.CUR_003'는 CUR 카드만"),
    ("curse uses COM effect", _edit("CardDef", "CUR_003", effectId="EFF.COM.G16"), f"{CARD}/CUR_003.effectId", "'EFF.COM.G16'는 COM 카드만"),
    ("monster refs COM effect", _edit("AllyMonsterDef", "RD15_M_HOL_NM01", dom="monsters-hol.xlsx", effectId="EFF.COM.G02"),
     "monsters-hol.xlsx/AllyMonsterDef/RD15_M_HOL_NM01.effectId", "카드만"),
    ("relic refs curse effect", _edit("RelicDef", "RD17-N01", dom="relics.xlsx", effectId="EFF.CUR_001"),
     "relics.xlsx/RelicDef/RD17-N01.effectId", "카드만"),
    ("F22 from monster card", _edit("CardDef", "RD15_C_G10", effectId="EFF.COM.G23"), f"{CARD}/RD15_C_G10.effectId", "스킬 카드의 effectId 단독"),
    ("F22 from ally monster", _edit("AllyMonsterDef", "RD15_M_HOL_NM01", dom="monsters-hol.xlsx", effectId="EFF.COM.G23"),
     "monsters-hol.xlsx/AllyMonsterDef/RD15_M_HOL_NM01.effectId", "스킬 카드의 effectId 단독"),
]


class CommonContractMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def run_edit(self, edit):
        tables = copy.deepcopy(self.base)
        edit(tables)
        return validate_tables(tables)

    def test_baseline_valid(self):
        rep = self.run_edit(lambda t: None)
        self.assertTrue(rep["ok"], rep["errors"])

    def test_rejections_report_exact_location_and_reason(self):
        for name, edit, prefix, fragment in REJECTIONS:
            with self.subTest(case=name):
                rep = self.run_edit(edit)
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, prefix, fragment), (name, prefix, fragment, rep["errors"]))

    def test_existing_nec_sacrifice_follow_up_exception_preserved(self):
        # IMP-040D: NEC 희생 뒤 몬스터 특성 참조(RD15_C_NEC_NM12 등)는 그대로 유효하다.
        cards = by_id(self.base["cards-nec.xlsx"]["CardDef"])
        self.assertEqual(cards["RD15_C_NEC_NM12"]["effectIds"], ["Sacrifice", "EFF.MON.NEC.NM12"])
        self.assertEqual(cards["RD15_C_NEC_GK04"]["effectIds"], ["Sacrifice", "EFF.NEC.GK04"])



# PM-FIX-01·02 (IMP-039E): 공식 효과 존재 여부와 무관하게 공식 공용·저주 카드 계약을 검증한다 (우회 차단).
def _strip_common_effects(keep=()):
    def edit(t):
        t[DOM]["EffectDef"] = [r for r in t[DOM]["EffectDef"] if r["id"] in keep]
    return edit


def _drop_common_effect_sheet(t):
    del t[DOM]["EffectDef"]


BYPASS_CASES = [
    # F01: 공식 효과 전체 제거 후 공식 카드 참조를 다른 유효 효과로 교체
    ("F01", _both(_strip_common_effects(), _edit("CardDef", "RD15_C_G02", effectId="EFF.ATK.ROUND1")),
     [(f"{CARD}/RD15_C_G02.effectId", "공식 공용·저주 카드")]),
    # F02: 공식 효과 전체 제거 후 공식 저주 카드 effectId 제거
    ("F02", _both(_strip_common_effects(), _edit("CardDef", "CUR_003", effectId=None)),
     [(f"{CARD}/CUR_003.effectId", "Curse")]),
    # F03: 공식 효과 미적재 상태에서 비용 변경
    ("F03", _both(_drop_common_effect_sheet, _edit("CardDef", "RD15_C_G02", cost=1), _edit("CardDef", "CUR_002", cost=1)),
     [(f"{CARD}/RD15_C_G02.cost", "공식 공용·저주 카드"), (f"{CARD}/CUR_002.cost", "공식 공용·저주 카드")]),
    # F04: 공식 효과 미적재 상태에서 종류·소유권 변경 (서로 맞춘 kind·classId 변경도 거부)
    ("F04", _both(_drop_common_effect_sheet, _edit("CardDef", "CUR_003", kind="Skill", classId="COM"),
                  _edit("CardDef", "RD15_C_G07", classId="CLASS.NEC")),
     [(f"{CARD}/CUR_003.kind", "공식 공용·저주 카드"), (f"{CARD}/CUR_003.classId", "공식 공용·저주 카드"),
      (f"{CARD}/RD15_C_G07.classId", "공식 공용·저주 카드")]),
    # F05: 공식 효과 미적재 상태에서 Exhaust/Ethereal 계약 위반
    ("F05", _both(_drop_common_effect_sheet, _edit("CardDef", "CUR_004", ethereal=None, exhaust=True),
                  _edit("CardDef", "RD15_C_G07", exhaust=True), _edit("CardDef", "CUR_001", exhaust=None)),
     [(f"{CARD}/CUR_004.ethereal", "ethereal"), (f"{CARD}/CUR_004.exhaust", "Exhaust"),
      (f"{CARD}/RD15_C_G07.exhaust", "Exhaust"), (f"{CARD}/CUR_001.exhaust", "exhaust")]),
    # F06: 공식 효과 일부 적재 상태의 기존 계약 위반
    ("F06", _both(_strip_common_effects(keep={"EFF.COM.G02"}), _edit("CardDef", "CUR_005", cost=2)),
     [(f"{CARD}/CUR_005.cost", "공식 공용·저주 카드")]),
]


class CommonContractBypassTests(unittest.TestCase):
    """PM-FIX-02 F01~F08: staging(Python) 경로. C# staging·전체 카탈로그는 Imp039e 테스트가 같은 사례를 검사한다 (F09)."""

    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def test_f01_to_f06_official_card_contract_enforced_without_official_effects(self):
        for name, edit, expected in BYPASS_CASES:
            for scope in ("full", "alone"):
                with self.subTest(case=name, scope=scope):
                    tables = copy.deepcopy(self.base) if scope == "full" else {DOM: copy.deepcopy(self.base[DOM])}
                    edit(tables)
                    rep = validate_tables(tables)
                    self.assertFalse(rep["ok"], name)
                    for prefix, fragment in expected:
                        self.assertTrue(has_error(rep, prefix, fragment), (name, scope, prefix, fragment, rep["errors"]))

    def test_f07_official_pending_external_policy_unchanged(self):
        alone = validate_tables({DOM: copy.deepcopy(self.base[DOM])})
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual((len(alone["pending_external_references"]), alone["resolved_internal_references"]), (17, 52))
        full = validate_tables(copy.deepcopy(self.base))
        self.assertTrue(full["ok"], full["errors"])
        # IMP-040E: +7+4, IMP-041A: +11+8, IMP-041B: +9+8 = 883, IMP-041C: +66 = 949
        self.assertEqual((len(full["pending_external_references"]), full["resolved_internal_references"]), (0, 836 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30))  # IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        # 공통 몬스터 미적재(monsters-common.xlsx) 보류는 계약 위반이 아니다.
        no_monsters = validate_tables({k: copy.deepcopy(v) for k, v in self.base.items() if k != "monsters-common.xlsx"})
        self.assertTrue(no_monsters["ok"], no_monsters["errors"])
        self.assertEqual((len(no_monsters["pending_external_references"]), no_monsters["resolved_internal_references"]), (7, 836 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30))  # IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        self.assertTrue(all(p["owner_domain"] == "monsters-common.xlsx" for p in no_monsters["pending_external_references"]))

    def test_f08_staging_without_common_domain_unchanged(self):
        # 공통 도메인(cards-common.xlsx, IMP-040E monsters-common.xlsx)이 없는 기존 staging 조합은 IMP-040D 시점 결과(보류 CUR_001 1건, 해결 783)를 유지한다.
        # IMP-041A·041B·041C·043B: 그 뒤에 추가된 enemies.xlsx·bosses.xlsx·encounters.xlsx·run-events.xlsx도 기존 조합에서 뺀다 (CUR_001 보류 추가).
        tables = {k: copy.deepcopy(v) for k, v in self.base.items() if k not in (DOM, "monsters-common.xlsx", "enemies.xlsx", "bosses.xlsx", "encounters.xlsx", "run-events.xlsx")}
        rep = validate_tables(tables)
        self.assertTrue(rep["ok"], rep["errors"])
        self.assertEqual([p["target_id"] for p in rep["pending_external_references"]], ["CUR_001"])
        self.assertEqual(rep["resolved_internal_references"], 783 + 6 + 20)  # FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6

if __name__ == "__main__":
    unittest.main()
