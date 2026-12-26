#!/usr/bin/env python3
"""IMP-040E (#200) 공용 몬스터 staging 계약과 RD-18 §6.11 (D-1~D-3, FIX-01~08) 테스트.

기대값은 RD-15 R4-A(A1~A7 사용자 승인), RD-18 부록 §1·§2, RD-18 §6.11에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp040eCommonMonsterDataContractTests.cs와 같다.
정적 데이터 계약만 검사한다. 특성 4종 실행은 RUNTIME-DEFERRED 후속 런타임 책임이다.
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
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
COM_MON = STAGING / "monsters-common.xlsx"
COM_CARDS = STAGING / "cards-common.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "monsters-common.xlsx"

# (코드, 이름, 카드 비용, HP, ATK, DEF, 도발, 특성)
OFFICIAL_MONSTERS = [
    ("G10", "예비 교대병", 1, 5, 2, 0, False, ["EFF.MON.COM.G10"]),
    ("G11", "쇠뇌 지원병", 2, 7, 4, 0, False, ["EFF.MON.COM.G11"]),
    ("G09", "전선 방벽병", 2, 8, 2, 2, True, []),
    ("G25", "중열 보병", 2, 8, 3, 1, False, []),
    ("G26", "전열 호위병", 2, 8, 2, 1, False, ["EFF.MON.COM.G26"]),
    ("G12", "포대 운반병", 3, 12, 3, 1, False, ["EFF.MON.COM.G12"]),
    ("G01", "중갑 수비병", 3, 14, 2, 2, False, []),
]

OFFICIAL_EFFECTS = {
    "EFF.MON.COM.G10": {"displayName": "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield", "kind": "Shield", "applicationMode": "Grant",
                        "amount": 1, "triggerEvent": "OnSummon", "targetScope": "EarliestOtherLivingAlly",
                        "sourceFilter": "ShieldAbsorbAndExpire"},
    "EFF.MON.COM.G11": {"displayName": "쇠뇌 지원병 · 소환 시 가장 이른 적 몬스터 피해", "kind": "Damage", "applicationMode": "Grant",
                        "amount": 2, "triggerEvent": "OnSummon", "targetScope": "EarliestLivingEnemyMonster",
                        "sourceFilter": "SkillDamageFormula"},
    "EFF.MON.COM.G26": {"displayName": "전열 호위병 · 턴 시작 가장 이른 다른 아군 Shield", "kind": "Shield", "applicationMode": "Grant",
                        "amount": 2, "triggerEvent": "PlayerTurnStart", "targetScope": "EarliestOtherLivingAlly",
                        "sourceFilter": "ShieldAbsorbAndExpire", "originalCardCombatLimit": 2,
                        "successRule": "ActualShieldGainAtLeastOne"},
    "EFF.MON.COM.G12": {"displayName": "포대 운반병 · 소환 시 적 몬스터 전체 피해", "kind": "Damage", "applicationMode": "Grant",
                        "amount": 2, "triggerEvent": "OnSummon", "targetScope": "AllEnemyMonsters",
                        "sourceFilter": "SkillDamageFormula"},
}

COMMON_MONSTER_IDS = sorted(f"RD15_M_{code}" for code, *_ in OFFICIAL_MONSTERS)


def appendix_common_monsters() -> dict[str, dict]:
    out = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 2.") or not raw.startswith("| `RD15_M_G"):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        out[cols[0].strip("`")] = {"name": cols[1], "hp": int(cols[4]), "atk": int(cols[5]), "def": int(cols[6]),
                                   "cardId": cols[7].strip("`")}
    return out


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class CommonMonsterWorkbookContractTests(unittest.TestCase):
    def test_7_monsters_and_4_effects_match_official_specs(self):
        self.assertTrue(COM_MON.exists(), "monsters-common.xlsx 파일이 없습니다.")
        appendix = appendix_common_monsters()
        self.assertEqual(sorted(appendix), COMMON_MONSTER_IDS)

        wb = read_rows(COM_MON)
        self.assertEqual(set(wb), {"AllyMonsterDef", "EffectDef"})
        monsters, effects = by_id(wb["AllyMonsterDef"]), by_id(wb["EffectDef"])
        self.assertEqual((len(monsters), len(effects)), (7, 4))
        cards = by_id([r for r in read_rows(COM_CARDS)["CardDef"] if r.get("kind") == "Monster"])
        self.assertEqual(len(cards), 7)

        for code, name, cost, hp, atk, df, taunt, traits in OFFICIAL_MONSTERS:
            mid, cid = f"RD15_M_{code}", f"RD15_C_{code}"
            row = monsters[mid]
            self.assertEqual((row["displayName"], row["kind"], row["classId"], row["hp"], row["atk"], row["def"]),
                             (name, "Normal", "COM", hp, atk, df), mid)
            self.assertEqual((appendix[mid]["name"], appendix[mid]["hp"], appendix[mid]["atk"], appendix[mid]["def"],
                              appendix[mid]["cardId"]), (name, hp, atk, df, cid), mid)
            self.assertEqual((cards[cid]["monsterId"], cards[cid]["cost"], cards[cid]["classId"]), (mid, cost, "COM"), cid)
            self.assertEqual(row.get("taunt"), "Defensive" if taunt else None, mid)
            self.assertNotIn("effectIds", row, mid)
            self.assertEqual(row.get("effectId"), traits[0] if traits else None, mid)
            self.assertNotIn("cost", row, mid)

        for eid, spec in OFFICIAL_EFFECTS.items():
            self.assertEqual({k: v for k, v in effects[eid].items() if k != "id"}, spec, eid)

    def test_staging_alone_pending_0_resolved_4_and_full_pending_0_resolved_847(self):
        alone = staging.validate_workbooks([COM_MON])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["table_counts"], {"AllyMonsterDef": 7, "EffectDef": 4})
        self.assertEqual(alone["pending_external_references"], [])
        self.assertEqual(alone["resolved_internal_references"], 4)

        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 517 + 11 + 26 + 12 + 25 + 53 + 20)  # IMP-041A: 26, IMP-041B: 12, IMP-041C: 25, IMP-043B: 53
        self.assertEqual((full["table_counts"]["CardDef"], full["table_counts"]["AllyMonsterDef"],
                          full["table_counts"]["EffectDef"], full["table_counts"]["PoolDef"]), (192, 100, 187 + 6 + 2 + 10, 16))
        # IMP-040E: 공용 몬스터 카드 monsterId 7건 해소 + 특성 참조 4건 (836 + 7 + 4 = 847), IMP-041A: +11+8, IMP-041B: +9+8 = 883
        self.assertEqual(full["pending_external_references"], [])
        self.assertEqual(full["resolved_internal_references"], 836 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041C: +66, IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6

    def test_directory_without_common_monsters_keeps_tracked_pending_external_policy(self):
        # FIX-06: 단일·부분 staging에서 공용 몬스터 도메인 미적재는 오류가 아니라 TrackedPendingExternal 7건이다.
        paths = [p for p in sorted(STAGING.glob("*.xlsx")) if p.name != DOM]
        rep = staging.validate_workbooks(paths)
        self.assertTrue(rep["ok"], rep["errors"])
        self.assertEqual(sorted(p["target_id"] for p in rep["pending_external_references"]), COMMON_MONSTER_IDS)
        self.assertEqual({p["owner_domain"] for p in rep["pending_external_references"]}, {DOM})
        self.assertEqual(rep["resolved_internal_references"], 836 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66 (인카운터 원소는 적·보스 도메인 소유), IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6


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


def _other(dom, table, rid, **changes):
    def edit(t):
        r = by_id(t[dom][table])[rid]
        for k, v in changes.items():
            if v is None:
                r.pop(k, None)
            else:
                r[k] = v
    return edit


def _both(*edits):
    def edit(t):
        for e in edits:
            e(t)
    return edit


def _remove_effects(*eids):
    def edit(t):
        t[DOM]["EffectDef"] = [r for r in t[DOM]["EffectDef"] if r["id"] not in eids]
    return edit


def _replace_effect(eid, row):
    def edit(t):
        rows = t[DOM]["EffectDef"]
        rows[[r["id"] for r in rows].index(eid)] = dict(row, id=eid)
    return edit


def _rename_monster(old, new):
    def edit(t):
        by_id(t[DOM]["AllyMonsterDef"])[old]["id"] = new
    return edit


M, E = f"{DOM}/AllyMonsterDef", f"{DOM}/EffectDef"

REJECTIONS = [
    # FIX-01: 공식 공용 몬스터 7종 고정
    ("G10 hp 6", _mon("RD15_M_G10", hp=6), f"{M}/RD15_M_G10.hp", "공식 공용 몬스터"),
    ("G01 displayName", _mon("RD15_M_G01", displayName="중장 수비병"), f"{M}/RD15_M_G01.displayName", "공식 공용 몬스터"),
    ("G25 kind Token", _mon("RD15_M_G25", kind="Token"), f"{M}/RD15_M_G25.kind", "Normal"),
    ("G11 classId CLASS.ELE", _mon("RD15_M_G11", classId="CLASS.ELE"), f"{M}/RD15_M_G11.classId", "COM"),
    ("G09 taunt missing", _mon("RD15_M_G09", taunt=None), f"{M}/RD15_M_G09.taunt", "Defensive"),
    ("G10 taunt extra", _mon("RD15_M_G10", taunt="Defensive"), f"{M}/RD15_M_G10.taunt", "도발이 없습니다"),
    ("G01 trait added", _mon("RD15_M_G01", effectId="EFF.MON.COM.G10"), f"{M}/RD15_M_G01.effectId", "특성 없는 공식 공용 몬스터"),
    ("G10 trait removed", _mon("RD15_M_G10", effectId=None), f"{M}/RD15_M_G10.effectId", "EFF.MON.COM.G10"),
    ("G10 trait swapped to G26", _both(_mon("RD15_M_G10", effectId="EFF.MON.COM.G26"), _mon("RD15_M_G26", effectId="EFF.MON.COM.G10")),
     f"{M}/RD15_M_G10.effectId", "공식 특성은 EFF.MON.COM.G10"),
    ("G12 extra cost field", _mon("RD15_M_G12", cost=3), f"{M}/RD15_M_G12.cost", "승인되지 않은 필드"),
    ("G25 element Fire", _mon("RD15_M_G25", element="Fire"), f"{M}/RD15_M_G25.element", "CLASS.ELE"),
    ("unregistered RD15_M_G99", lambda t: t[DOM]["AllyMonsterDef"].append(
        {"id": "RD15_M_G99", "displayName": "임의", "kind": "Normal", "classId": "COM", "hp": 5, "atk": 2, "def": 0}),
     f"{M}/RD15_M_G99.id", "공식 공용 몬스터 7종"),
    # FIX-02: 공식 특성 효과 4종 고정
    ("G10 amount 2", _eff("EFF.MON.COM.G10", amount=2), f"{E}/EFF.MON.COM.G10.amount", "공식 공용 몬스터 특성"),
    ("G10 displayName", _eff("EFF.MON.COM.G10", displayName="임의"), f"{E}/EFF.MON.COM.G10.displayName", "공식 공용 몬스터 특성"),
    ("G10 self target", _eff("EFF.MON.COM.G10", targetScope="Self"), f"{E}/EFF.MON.COM.G10.targetScope", "EarliestOtherLivingAlly"),
    ("G26 selectable target", _eff("EFF.MON.COM.G26", targetScope="OtherAllyOne"), f"{E}/EFF.MON.COM.G26.targetScope", "EarliestOtherLivingAlly"),
    ("G11 boss-inclusive target", _eff("EFF.MON.COM.G11", targetScope="EarliestLivingEnemy"),
     f"{E}/EFF.MON.COM.G11.targetScope", "EarliestLivingEnemyMonster"),
    ("G11 revive trigger", _eff("EFF.MON.COM.G11", triggerEvent="OnSummonOrSelfRevived"), f"{E}/EFF.MON.COM.G11.triggerEvent", "OnSummon"),
    ("G12 single target", _eff("EFF.MON.COM.G12", targetScope="EnemyOne"), f"{E}/EFF.MON.COM.G12.targetScope", "AllEnemyMonsters"),
    ("G12 fixed damage", _eff("EFF.MON.COM.G12", sourceFilter="FixedShieldable"), f"{E}/EFF.MON.COM.G12.sourceFilter", "SkillDamageFormula"),
    ("G12 extra statusId", _eff("EFF.MON.COM.G12", statusId="STATUS_BURN"), f"{E}/EFF.MON.COM.G12.statusId", "승인되지 않은 필드"),
    ("G26 limit 3", _eff("EFF.MON.COM.G26", originalCardCombatLimit=3), f"{E}/EFF.MON.COM.G26.originalCardCombatLimit", "2"),
    ("G26 successRule missing", _eff("EFF.MON.COM.G26", successRule=None), f"{E}/EFF.MON.COM.G26.successRule", "ActualShieldGainAtLeastOne"),
    ("G26 entity limit", _eff("EFF.MON.COM.G26", originalCardCombatLimit=None, entityCombatLimit=2),
     f"{E}/EFF.MON.COM.G26.entityCombatLimit", "승인되지 않은 필드"),
    ("unregistered EFF.MON.COM.G99", lambda t: t[DOM]["EffectDef"].append(
        {"id": "EFF.MON.COM.G99", "displayName": "임의", "kind": "Shield", "applicationMode": "Grant", "amount": 1,
         "triggerEvent": "OnSummon", "targetScope": "Self", "sourceFilter": "ShieldAbsorbAndExpire"}),
     f"{E}/EFF.MON.COM.G99.id", "공식 공용 몬스터 특성 4종"),
    ("COM-only scope borrowed by ELE", _other("monsters-ele.xlsx", "EffectDef", "EFF.MON.ELE.NM12", targetScope="EarliestOtherLivingAlly"),
     "monsters-ele.xlsx/EffectDef/EFF.MON.ELE.NM12.targetScope", "공식 공용 몬스터 특성 전용"),
    ("COM-only scope borrowed by NEC", _other("monsters-nec.xlsx", "EffectDef", "EFF.MON.NEC.NM05", targetScope="EarliestLivingEnemyMonster"),
     "monsters-nec.xlsx/EffectDef/EFF.MON.NEC.NM05.targetScope", "공식 공용 몬스터 특성 전용"),
    # FIX-03: 클래스 소유권
    ("HOL monster refs COM trait", _both(_other("monsters-hol.xlsx", "AllyMonsterDef", "RD15_M_HOL_NM05", effectId="EFF.MON.COM.G10"),
                                         _mon("RD15_M_G10", effectId=None)),
     "monsters-hol.xlsx/AllyMonsterDef/RD15_M_HOL_NM05.effectId", "COM 아군 몬스터만"),
    ("COM monster refs HOL trait", _both(_mon("RD15_M_G25", effectId="EFF.MON.HOL.NM06"),
                                        _other("monsters-hol.xlsx", "AllyMonsterDef", "RD15_M_HOL_NM06", effectId=None)),
     f"{M}/RD15_M_G25.effectId", "CLASS.HOL 아군 몬스터만"),
    ("COM trait as CombatHeal", _eff("EFF.MON.COM.G10", kind="Heal"), f"{M}/RD15_M_G10.effectId", "CombatHeal"),
    # FIX-04: 카드 효과와 몬스터 특성 분리
    ("COM monster refs EFF.COM card effect", _mon("RD15_M_G25", effectId="EFF.COM.G03"), f"{M}/RD15_M_G25.effectId", "카드만"),
    ("COM monster refs curse effect", _mon("RD15_M_G01", effectId="EFF.CUR_001"), f"{M}/RD15_M_G01.effectId", "카드만"),
    ("common card refs COM trait", _other("cards-common.xlsx", "CardDef", "RD15_C_G02", effectId="EFF.MON.COM.G11"),
     "cards-common.xlsx/CardDef/RD15_C_G02.effectId", "몬스터"),
    ("relic refs COM trait", _other("relics.xlsx", "RelicDef", "RD17-N01", effectId="EFF.MON.COM.G12"),
     "relics.xlsx/RelicDef/RD17-N01.effectId", "몬스터"),
    # FIX-06: 공식 검증 우회 차단
    ("all 4 official effects removed", _remove_effects(*OFFICIAL_EFFECTS), f"{M}/RD15_M_G10.effectId", "EFF.MON.COM.G10"),
    ("official effect replaced by other valid effect", _replace_effect("EFF.MON.COM.G10", {
        "displayName": "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield", "kind": "Shield", "applicationMode": "Grant", "amount": 2,
        "triggerEvent": "OnSummon", "targetScope": "Self", "sourceFilter": "ShieldAbsorbAndExpire"}),
     f"{E}/EFF.MON.COM.G10.targetScope", "EarliestOtherLivingAlly"),
    ("G26 trait reference removed", _mon("RD15_M_G26", effectId=None), f"{M}/RD15_M_G26.effectId", "EFF.MON.COM.G26"),
    ("effect removed + stats/name/kind tampered", _both(_remove_effects("EFF.MON.COM.G11"),
                                                        _mon("RD15_M_G11", atk=5, displayName="쇠뇌병", kind="Token")),
     f"{M}/RD15_M_G11.atk", "공식 공용 몬스터"),
    ("official monster ID tampered", _rename_monster("RD15_M_G10", "RD15_M_G13"), f"{M}/RD15_M_G13.id", "공식 공용 몬스터 7종"),
    ("official monster ID tampered leaves card reference unresolved", _rename_monster("RD15_M_G10", "RD15_M_G13"),
     "cards-common.xlsx/CardDef/RD15_C_G10.monsterId", "소유 도메인 'monsters-common.xlsx'"),
    ("official monster row removed while domain loaded", lambda t: t[DOM].__setitem__(
        "AllyMonsterDef", [r for r in t[DOM]["AllyMonsterDef"] if r["id"] != "RD15_M_G25"]),
     "cards-common.xlsx/CardDef/RD15_C_G25.monsterId", "소유 도메인 'monsters-common.xlsx'"),
]


class CommonMonsterMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))} if COM_MON.exists() else None

    def test_rejections_report_exact_location_and_reason(self):
        self.assertIsNotNone(self.base, "monsters-common.xlsx 파일이 없습니다.")
        for name, edit, prefix, fragment in REJECTIONS:
            with self.subTest(case=name):
                tables = copy.deepcopy(self.base)
                edit(tables)
                rep = validate_tables(tables)
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, prefix, fragment), (name, prefix, fragment, rep["errors"]))

    def test_tampered_ids_and_effect_removal_also_fail_standalone(self):
        # 단독 파일 검증에서도 공식 ID 계약과 같은 도메인 누락 참조는 활성화 조건 없이 거부한다.
        alone = copy.deepcopy(self.base[DOM])
        by_id(alone["AllyMonsterDef"])["RD15_M_G12"]["hp"] = 11
        alone["EffectDef"] = [r for r in alone["EffectDef"] if r["id"] != "EFF.MON.COM.G26"]
        rep = validate_tables({DOM: alone})
        self.assertTrue(has_error(rep, f"{M}/RD15_M_G12.hp", "공식 공용 몬스터"), rep["errors"])
        self.assertTrue(has_error(rep, f"{M}/RD15_M_G26.effectId", "EFF.MON.COM.G26"), rep["errors"])


if __name__ == "__main__":
    unittest.main()
