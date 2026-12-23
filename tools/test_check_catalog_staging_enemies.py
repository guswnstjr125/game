#!/usr/bin/env python3
"""IMP-041A (#201) 일반·정예 적 staging 계약과 RD-18 §6.12 (D-1~D-4, FIX-01~08) 테스트.

기대값은 RD-16 §5·§6·§11(사용자 승인 수치), RD-18 부록 §3, IMP-041A CONTRACT-FIX-01 승인 스키마에서 가져온다.
거부 사례 표는 DarkLegion/Assets/_Project/Tests/EditMode/Imp041aEnemyDataContractTests.cs와 같다 (3경로 일치).
정적 데이터·스키마·연결 계약만 검사한다. 공격 횟수·부가 효과·소환·저주·도발 실행과 원인 ID 발급은
ENEMY-RT-01~03 (OWNER-UNRESOLVED, IMP-044 이전 필수 해결) 책임이다.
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
ENEMIES = STAGING / "enemies.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"
DOM = "enemies.xlsx"


def _enemy(eid, name, kind, floor, hp, atk, df, attack_count=1, **extra):
    row = {"id": eid, "displayName": name, "kind": kind, "floor": floor, "hp": hp, "atk": atk, "def": df,
           "actionClass": "DirectAttack", "attackCount": attack_count}
    row.update(extra)
    return row


SUMMON = {"summonCount": 1, "summonCombatLimit": 1}
OFFICIAL_ENEMIES = [
    _enemy("RD16-N11", "해골 병사", "Normal", 1, 8, 2, 0),
    _enemy("RD16-N12", "시체 벌레", "Normal", 1, 10, 3, 0, combatSpawnLimit=1),
    _enemy("RD16-N13", "뼈 방패", "Normal", 1, 8, 2, 1, taunt="Defensive"),
    _enemy("RD16-N21", "독이끼", "Normal", 2, 10, 2, 0, effectId="EFF.ENE.N21"),
    _enemy("RD16-N22", "이끼 덩굴", "Normal", 2, 12, 3, 1),
    _enemy("RD16-N23", "가시 늑대", "Normal", 2, 14, 4, 0, combatSpawnLimit=1),
    _enemy("RD16-N31", "성소 망령", "Normal", 3, 14, 3, 0, effectId="EFF.ENE.N31"),
    _enemy("RD16-N32", "속박 수도사", "Normal", 3, 16, 3, 1, effectId="EFF.ENE.N32"),
    _enemy("RD16-N33", "저주 종", "Normal", 3, 12, 4, 0, fieldConcurrentLimit=1),
    _enemy("RD16-N41", "타락 기사", "Normal", 4, 16, 4, 1),
    _enemy("RD16-N42", "사슬 사제", "Normal", 4, 14, 3, 0, effectId="EFF.ENE.N42"),
    _enemy("RD16-N43", "성전 파수", "Normal", 4, 18, 5, 0, combatSpawnLimit=1),
    _enemy("RD16-N51", "심연 감시", "Normal", 5, 18, 4, 1),
    _enemy("RD16-N52", "공허 발톱", "Normal", 5, 16, 5, 0, combatSpawnLimit=1),
    _enemy("RD16-N53", "절망 신도", "Normal", 5, 22, 4, 1),
    _enemy("RD16-L1", "납골 문지기", "Elite", 1, 16, 3, 1, taunt="Defensive", summonEnemyId="RD16-N11", **SUMMON),
    _enemy("RD16-L2", "독림 추적자", "Elite", 2, 18, 3, 0, 2, effectId="EFF.ENE.L2", summonEnemyId="RD16-N21", **SUMMON),
    _enemy("RD16-L3", "성소 심부름꾼", "Elite", 3, 20, 4, 1, summonEnemyId="RD16-N33", **SUMMON,
           curseEffectId="CreateBattleCurse", curseCardId="CUR_001", curseCount=1, curseActionStep=2),
    _enemy("RD16-L4", "타락 집행관", "Elite", 4, 24, 4, 1, effectId="EFF.ENE.L4", summonEnemyId="RD16-N42", **SUMMON),
    _enemy("RD16-L5", "심연 사냥꾼", "Elite", 5, 26, 3, 1, 2, summonEnemyId="RD16-N51", **SUMMON),
]


def _rider(name, status, **extra):
    row = {"displayName": name, "kind": "ApplyStatus", "statusId": status, "amount": 1,
           "triggerEvent": "OnOwnDirectAttack", "targetScope": "AttackTargetMonster"}
    row.update(extra)
    return row


OFFICIAL_EFFECTS = {
    "EFF.ENE.N21": _rider("독이끼 · 직접 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON"),
    "EFF.ENE.N31": _rider("성소 망령 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
    "EFF.ENE.N32": _rider("속박 수도사 · 직접 공격 대상 아군 몬스터 Bind 1", "STATUS_BIND"),
    "EFF.ENE.N42": _rider("사슬 사제 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
    "EFF.ENE.L2": _rider("독림 추적자 · 행동의 첫 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON",
                         sourceFilter="FirstAttackOfAction"),
    # D-3 (A안): 그 직접 공격의 실제 대상(몬스터·플레이어), 생존·실제 지속 증가 성공만 전투당 1회, 성공 시 성전 압박
    "EFF.ENE.L4": _rider("타락 집행관 · 직접 공격 대상 Vulnerable 1 · 성전 압박", "STATUS_VULNERABLE",
                         targetScope="DirectAttackTarget", sourceFilter="SurvivingTargetOnly",
                         successRule="ActualVulnerableDurationIncrease", limitScope="Combat", limitCount=1,
                         floorEffectId="FD.CRUSADE_PRESSURE"),
}

ENEMY_IDS = sorted(r["id"] for r in OFFICIAL_ENEMIES)


def appendix_enemies() -> dict[str, dict]:
    out = {}
    section = ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            section = raw
            continue
        if not section.startswith("## 3.") or not raw.startswith(("| `RD16-N", "| `RD16-L")):
            continue
        cols = [c.strip() for c in raw.strip().strip("|").split("|")]
        out[cols[0].strip("`")] = {"name": cols[1], "floor": int(cols[2]), "kind": cols[3],
                                   "hp": int(cols[4]), "atk": int(cols[5]), "def": int(cols[6])}
    return out


def validate_tables(file_map: dict[str, dict[str, list[dict]]]) -> dict:
    with tempfile.TemporaryDirectory() as tmp:
        paths = [write_tables(pathlib.Path(tmp) / name, tables) for name, tables in file_map.items()]
        return staging.validate_workbooks(paths)


def has_error(report: dict, prefix: str, *fragments: str) -> bool:
    return any(e.startswith(prefix) and all(f in e for f in fragments) for e in report["errors"])


class EnemyWorkbookContractTests(unittest.TestCase):
    def test_f01_20_enemies_and_6_effects_match_approved_data(self):
        self.assertTrue(ENEMIES.exists(), "enemies.xlsx 파일이 없습니다.")
        wb = read_rows(ENEMIES)
        self.assertEqual(set(wb), {"EnemyDef", "EffectDef"})
        enemies, effects = by_id(wb["EnemyDef"]), by_id(wb["EffectDef"])
        self.assertEqual(sorted(enemies), ENEMY_IDS)
        self.assertEqual(sorted(effects), sorted(OFFICIAL_EFFECTS))
        appendix = appendix_enemies()
        self.assertEqual(sorted(appendix), ENEMY_IDS)
        for expected in OFFICIAL_ENEMIES:
            eid = expected["id"]
            self.assertEqual(enemies[eid], expected, eid)
            a = appendix[eid]
            self.assertEqual((a["name"], a["floor"], a["hp"], a["atk"], a["def"], a["kind"]),
                             (expected["displayName"], expected["floor"], expected["hp"], expected["atk"], expected["def"],
                              "일반" if expected["kind"] == "Normal" else "정예"), eid)
        for eid, spec in OFFICIAL_EFFECTS.items():
            self.assertEqual({k: v for k, v in effects[eid].items() if k != "id"}, spec, eid)

    def test_f16_staging_alone_pending_8_resolved_11(self):
        alone = staging.validate_workbooks([ENEMIES])
        self.assertTrue(alone["ok"], alone["errors"])
        self.assertEqual(alone["table_counts"], {"EnemyDef": 20, "EffectDef": 6})
        # statusId 6 + curseCardId CUR_001 1 + floorEffectId FD.CRUSADE_PRESSURE 1 (curseEffectId HandlerId는 세지 않는다)
        self.assertEqual(sorted((p["target_id"], p["owner_domain"]) for p in alone["pending_external_references"]), sorted([
            ("STATUS_POISON", "statuses-buffs.xlsx"), ("STATUS_WEAK", "statuses-buffs.xlsx"), ("STATUS_BIND", "statuses-buffs.xlsx"),
            ("STATUS_WEAK", "statuses-buffs.xlsx"), ("STATUS_POISON", "statuses-buffs.xlsx"), ("STATUS_VULNERABLE", "statuses-buffs.xlsx"),
            ("CUR_001", "cards-common.xlsx"), ("FD.CRUSADE_PRESSURE", "statuses-buffs.xlsx"),
        ]))
        # effectId 6 + summonEnemyId 5
        self.assertEqual(alone["resolved_internal_references"], 11)

    def test_full_14_files_554_rows_pending_0_resolved_866(self):
        all_paths = sorted(STAGING.glob("*.xlsx"))
        self.assertEqual(len(all_paths), 17)  # IMP-043B: run-events.xlsx 추가; IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx 추가
        full = staging.validate_workbooks(all_paths)
        self.assertTrue(full["ok"], full["errors"])
        self.assertEqual(sum(full["table_counts"].values()), 528 + 26 + 12 + 25 + 53 + 20)  # IMP-043B: 53
        counts = full["table_counts"]
        self.assertEqual((counts["EnemyDef"], counts["EffectDef"], counts["CardDef"], counts["AllyMonsterDef"], counts["PoolDef"]),
                         (25, 205, 192, 100, 16))
        self.assertEqual(full["pending_external_references"], [])
        # 847 + 적 내부 11 + 외부 해소 8 + 보스 내부 9 + 외부 해소 8 = 883
        self.assertEqual(full["resolved_internal_references"], 847 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041C: 인카운터 원소 66, IMP-043B: run-events 참조 49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6

    def test_f16_directory_without_enemies_is_unchanged(self):
        paths = [p for p in sorted(STAGING.glob("*.xlsx")) if p.name not in (DOM, "bosses.xlsx", "encounters.xlsx", "run-events.xlsx")]  # IMP-041C: encounters.xlsx도 적을 배치 참조, IMP-043B: run-events.xlsx는 편성을 참조 (기존 조합 유지)
        rep = staging.validate_workbooks(paths)
        self.assertTrue(rep["ok"], rep["errors"])
        self.assertEqual(rep["pending_external_references"], [])
        self.assertEqual(rep["resolved_internal_references"], 847 + 6 + 30)  # FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6


def _set(dom, table, rid, **changes):
    def edit(t):
        r = by_id(t[dom][table])[rid]
        for k, v in changes.items():
            if v is None:
                r.pop(k, None)
            else:
                r[k] = v
    return edit


def _ene(rid, **changes):
    return _set(DOM, "EnemyDef", rid, **changes)


def _eff(rid, **changes):
    return _set(DOM, "EffectDef", rid, **changes)


def _both(*edits):
    def edit(t):
        for e in edits:
            e(t)
    return edit


def _remove(dom, table, *ids):
    def edit(t):
        t[dom][table] = [r for r in t[dom][table] if r["id"] not in ids]
    return edit


def _add(dom, table, row):
    return lambda t: t[dom][table].append(dict(row))


def _replace_effect(eid, row):
    def edit(t):
        rows = t[DOM]["EffectDef"]
        rows[[r["id"] for r in rows].index(eid)] = dict(row, id=eid)
    return edit


def _rename(rid, new):
    def edit(t):
        by_id(t[DOM]["EnemyDef"])[rid]["id"] = new
    return edit


EN, EF = f"{DOM}/EnemyDef", f"{DOM}/EffectDef"
OFFICIAL = "공식 일반·정예 적"
OFF_EFF = "공식 적 효과"
UNAPPROVED = "승인되지 않은 필드"

REJECTIONS = [
    # F02: ID·이름·종류·층·능력치 변조
    ("N11 hp 9", _ene("RD16-N11", hp=9), f"{EN}/RD16-N11.hp", OFFICIAL),
    ("N12 displayName", _ene("RD16-N12", displayName="시체 구더기"), f"{EN}/RD16-N12.displayName", OFFICIAL),
    ("N13 kind Elite", _ene("RD16-N13", kind="Elite"), f"{EN}/RD16-N13.kind", OFFICIAL),
    ("L1 floor 2", _ene("RD16-L1", floor=2), f"{EN}/RD16-L1.floor", OFFICIAL),
    ("L5 def 0", _ene("RD16-L5", **{"def": 0}), f"{EN}/RD16-L5.def", OFFICIAL),
    ("N53 atk 5", _ene("RD16-N53", atk=5), f"{EN}/RD16-N53.atk", OFFICIAL),
    ("N21 actionClass SingleSpecial", _ene("RD16-N21", actionClass="SingleSpecial"), f"{EN}/RD16-N21.actionClass", "DirectAttack"),
    ("N22 floor missing", _ene("RD16-N22", floor=None), f"{EN}/RD16-N22.floor", OFFICIAL),
    ("N12 ID tampered to RD16-N14", _rename("RD16-N12", "RD16-N14"), f"{EN}/RD16-N14.id", "20종에 등록되지 않은"),
    ("N11 ID tampered leaves L1 summon unresolved", _rename("RD16-N11", "RD16-N19"), f"{EN}/RD16-L1.summonEnemyId", "'RD16-N11'"),
    ("unregistered RD16-L6", _add(DOM, "EnemyDef", _enemy("RD16-L6", "임의", "Elite", 5, 20, 3, 1)), f"{EN}/RD16-L6.id",
     "20종에 등록되지 않은"),
    # F03: 공격 횟수
    ("L2 attackCount 1", _ene("RD16-L2", attackCount=1), f"{EN}/RD16-L2.attackCount", OFFICIAL),
    ("N11 attackCount 2", _ene("RD16-N11", attackCount=2), f"{EN}/RD16-N11.attackCount", OFFICIAL),
    ("L5 attackCount missing", _ene("RD16-L5", attackCount=None), f"{EN}/RD16-L5.attackCount", OFFICIAL),
    # F04: 소환 대상·수·한도
    ("L1 summons N12", _ene("RD16-L1", summonEnemyId="RD16-N12"), f"{EN}/RD16-L1.summonEnemyId", "RD16-N11"),
    ("L5 summons elite L1", _ene("RD16-L5", summonEnemyId="RD16-L1"), f"{EN}/RD16-L5.summonEnemyId", "RD16-N51"),
    ("L3 summonCount 2", _ene("RD16-L3", summonCount=2), f"{EN}/RD16-L3.summonCount", OFFICIAL),
    ("L4 summonCombatLimit 2", _ene("RD16-L4", summonCombatLimit=2), f"{EN}/RD16-L4.summonCombatLimit", OFFICIAL),
    # F05: 소환 필드 일부만
    ("L2 summonEnemyId removed", _ene("RD16-L2", summonEnemyId=None), f"{EN}/RD16-L2.summonEnemyId", OFFICIAL),
    ("L1 summonCount removed", _ene("RD16-L1", summonCount=None), f"{EN}/RD16-L1.summonCount", OFFICIAL),
    ("N11 gets summon fields", _ene("RD16-N11", summonEnemyId="RD16-N12", summonCount=1, summonCombatLimit=1),
     f"{EN}/RD16-N11.summonEnemyId", UNAPPROVED),
    # F06: L2 첫 공격 한정
    ("L2 sourceFilter removed", _eff("EFF.ENE.L2", sourceFilter=None), f"{EF}/EFF.ENE.L2.sourceFilter", "FirstAttackOfAction"),
    ("N21 gets FirstAttackOfAction", _eff("EFF.ENE.N21", sourceFilter="FirstAttackOfAction"), f"{EF}/EFF.ENE.N21.sourceFilter", UNAPPROVED),
    # F07: L3 저주 생성
    ("L3 curse handler CrusadePressure", _ene("RD16-L3", curseEffectId="CrusadePressure"), f"{EN}/RD16-L3.curseEffectId", "CreateBattleCurse"),
    ("L3 curse handler is an effect ID", _ene("RD16-L3", curseEffectId="EFF.ENE.N21"), f"{EN}/RD16-L3.curseEffectId", "CreateBattleCurse"),
    ("L3 curseCardId CUR_002", _ene("RD16-L3", curseCardId="CUR_002"), f"{EN}/RD16-L3.curseCardId", "CUR_001"),
    ("L3 curseCount 2", _ene("RD16-L3", curseCount=2), f"{EN}/RD16-L3.curseCount", OFFICIAL),
    ("L3 curseActionStep 3", _ene("RD16-L3", curseActionStep=3), f"{EN}/RD16-L3.curseActionStep", OFFICIAL),
    ("L3 curseCardId removed", _ene("RD16-L3", curseCardId=None), f"{EN}/RD16-L3.curseCardId", OFFICIAL),
    ("L2 gets curse fields", _ene("RD16-L2", curseEffectId="CreateBattleCurse", curseCardId="CUR_001", curseCount=1, curseActionStep=2),
     f"{EN}/RD16-L2.curseEffectId", UNAPPROVED),
    # F08: L4 대상·성공 규칙·한도·성전 압박
    ("L4 targetScope monster only", _eff("EFF.ENE.L4", targetScope="AttackTargetMonster"), f"{EF}/EFF.ENE.L4.targetScope", "DirectAttackTarget"),
    ("L4 successRule other", _eff("EFF.ENE.L4", successRule="ActualGainAtLeastOne"), f"{EF}/EFF.ENE.L4.successRule",
     "ActualVulnerableDurationIncrease"),
    ("L4 sourceFilter removed", _eff("EFF.ENE.L4", sourceFilter=None), f"{EF}/EFF.ENE.L4.sourceFilter", "SurvivingTargetOnly"),
    ("L4 limitCount 2", _eff("EFF.ENE.L4", limitCount=2), f"{EF}/EFF.ENE.L4.limitCount", OFF_EFF),
    ("L4 limitScope Round", _eff("EFF.ENE.L4", limitScope="Round"), f"{EF}/EFF.ENE.L4.limitScope", "Combat"),
    ("L4 floorEffectId removed", _eff("EFF.ENE.L4", floorEffectId=None), f"{EF}/EFF.ENE.L4.floorEffectId", "FD.CRUSADE_PRESSURE"),
    ("L4 statusId Weak", _eff("EFF.ENE.L4", statusId="STATUS_WEAK"), f"{EF}/EFF.ENE.L4.statusId", "STATUS_VULNERABLE"),
    # F09: 도발 (D-2: N13·L1만)
    ("N13 taunt removed", _ene("RD16-N13", taunt=None), f"{EN}/RD16-N13.taunt", "Defensive"),
    ("L1 taunt Offensive", _ene("RD16-L1", taunt="Offensive"), f"{EN}/RD16-L1.taunt", "Defensive"),
    ("N11 taunt added", _ene("RD16-N11", taunt="Defensive"), f"{EN}/RD16-N11.taunt", "도발이 없습니다"),
    ("L2 taunt added", _ene("RD16-L2", taunt="Defensive"), f"{EN}/RD16-L2.taunt", "도발이 없습니다"),
    # F10: 편성 제한
    ("N12 combatSpawnLimit removed", _ene("RD16-N12", combatSpawnLimit=None), f"{EN}/RD16-N12.combatSpawnLimit", OFFICIAL),
    ("N33 fieldConcurrentLimit 2", _ene("RD16-N33", fieldConcurrentLimit=2), f"{EN}/RD16-N33.fieldConcurrentLimit", OFFICIAL),
    ("N33 combat limit instead of field limit", _ene("RD16-N33", fieldConcurrentLimit=None, combatSpawnLimit=1),
     f"{EN}/RD16-N33.combatSpawnLimit", UNAPPROVED),
    ("N11 combatSpawnLimit added", _ene("RD16-N11", combatSpawnLimit=1), f"{EN}/RD16-N11.combatSpawnLimit", UNAPPROVED),
    # F11: 효과 제거
    ("N21 effectId removed", _ene("RD16-N21", effectId=None), f"{EN}/RD16-N21.effectId", "EFF.ENE.N21"),
    ("N21 effectId not a string", _ene("RD16-N21", effectId=5), f"{EN}/RD16-N21.effectId", "비어 있지 않은 문자열"),
    ("all 6 effects removed", _remove(DOM, "EffectDef", *OFFICIAL_EFFECTS), f"{EN}/RD16-N21.effectId", "'EFF.ENE.N21'"),
    ("N11 gets an effect", _ene("RD16-N11", effectId="EFF.ENE.N21"), f"{EN}/RD16-N11.effectId", UNAPPROVED),
    # F12: 다른 유효 참조로 바꿔치기
    ("N31 effect swapped to N42", _ene("RD16-N31", effectId="EFF.ENE.N42"), f"{EN}/RD16-N31.effectId", "EFF.ENE.N31"),
    ("N42 effect replaced by other valid ApplyStatus", _replace_effect("EFF.ENE.N42", dict(OFFICIAL_EFFECTS["EFF.ENE.N42"],
                                                                                         statusId="STATUS_POISON")),
     f"{EF}/EFF.ENE.N42.statusId", "STATUS_WEAK"),
    ("N21 refs card effect", _ene("RD16-N21", effectId="EFF.CUR_001"), f"{EN}/RD16-N21.effectId", "EFF.ENE.N21"),
    # F13: 적재된 도메인의 행 삭제 (수량 보존 우회는 전체 카탈로그 경로에서 검사)
    ("N12 row removed while domain loaded", _remove(DOM, "EnemyDef", "RD16-N12"), f"{EN}/RD16-N12.id", OFFICIAL),
    ("L4 effect and its reference removed", _both(_remove(DOM, "EffectDef", "EFF.ENE.L4"), _ene("RD16-L4", effectId=None)),
     f"{EF}/EFF.ENE.L4.id", OFF_EFF),
    # F14: 새 필드 위치·전용 어휘·참조 소유권
    ("unregistered EFF.ENE.N99", _add(DOM, "EffectDef", dict(OFFICIAL_EFFECTS["EFF.ENE.N21"], id="EFF.ENE.N99")),
     f"{EF}/EFF.ENE.N99.id", "6종에 등록되지 않은"),
    ("N21 effect extra limitScope", _eff("EFF.ENE.N21", limitScope="Combat", limitCount=1), f"{EF}/EFF.ENE.N21.limitScope", UNAPPROVED),
    ("N11 extra cost field", _ene("RD16-N11", cost=1), f"{EN}/RD16-N11.cost", UNAPPROVED),
    ("relic gets attackCount", _set("relics.xlsx", "RelicDef", "RD17-N01", attackCount=2), "relics.xlsx/RelicDef/RD17-N01.attackCount",
     "전용 필드"),
    ("monster gets summonEnemyId", _set("monsters-nec.xlsx", "AllyMonsterDef", "RD15_M_NEC_SM01", summonEnemyId="RD16-N11"),
     "monsters-nec.xlsx/AllyMonsterDef/RD15_M_NEC_SM01.summonEnemyId", "전용 필드"),
    ("curse effect gets floorEffectId", _set("cards-common.xlsx", "EffectDef", "EFF.CUR_001", floorEffectId="FD.CRUSADE_PRESSURE"),
     "cards-common.xlsx/EffectDef/EFF.CUR_001.floorEffectId", "EFF.ENE.L4"),
    ("NEC effect borrows OnOwnDirectAttack", _set("monsters-nec.xlsx", "EffectDef", "EFF.MON.NEC.NM05", triggerEvent="OnOwnDirectAttack"),
     "monsters-nec.xlsx/EffectDef/EFF.MON.NEC.NM05.triggerEvent", "공식 일반·정예 적 효과 전용"),
    ("card effect borrows AttackTargetMonster", _set("cards-common.xlsx", "EffectDef", "EFF.COM.G03", targetScope="AttackTargetMonster"),
     "cards-common.xlsx/EffectDef/EFF.COM.G03.targetScope", "공식 일반·정예 적 효과 전용"),
    ("N21 borrows L4 success rule", _eff("EFF.ENE.N21", successRule="ActualVulnerableDurationIncrease"),
     f"{EF}/EFF.ENE.N21.successRule", "공식 일반·정예 적 효과 전용"),
    ("relic refs enemy effect", _set("relics.xlsx", "RelicDef", "RD17-N01", effectId="EFF.ENE.N21"),
     "relics.xlsx/RelicDef/RD17-N01.effectId", "EnemyDef만"),
    ("card refs enemy effect", _set("cards-common.xlsx", "CardDef", "RD15_C_G02", effectId="EFF.ENE.L4"),
     "cards-common.xlsx/CardDef/RD15_C_G02.effectId", "EnemyDef만"),
    # F17: 소유 도메인이 적재됐는데 대상이 없으면 InvalidReference
    ("STATUS_BIND removed while statuses loaded", _remove("statuses-buffs.xlsx", "StatusDef", "STATUS_BIND"),
     f"{EF}/EFF.ENE.N32.statusId", "소유 도메인 'statuses-buffs.xlsx'"),
    ("FD.CRUSADE_PRESSURE removed while statuses loaded", _remove("statuses-buffs.xlsx", "FloorEffectDef", "FD.CRUSADE_PRESSURE"),
     f"{EF}/EFF.ENE.L4.floorEffectId", "소유 도메인 'statuses-buffs.xlsx'"),
    ("L3 curse card is not a curse", _ene("RD16-L3", curseCardId="RD15_C_G02"), f"{EN}/RD16-L3.curseCardId", "저주 카드"),
]


class EnemyMutationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))} if ENEMIES.exists() else None

    def test_rejections_report_exact_location_and_reason(self):
        self.assertIsNotNone(self.base, "enemies.xlsx 파일이 없습니다.")
        for name, edit, prefix, fragment in REJECTIONS:
            with self.subTest(case=name):
                tables = copy.deepcopy(self.base)
                edit(tables)
                rep = validate_tables(tables)
                self.assertFalse(rep["ok"], name)
                self.assertTrue(has_error(rep, prefix, fragment), (name, prefix, fragment, rep["errors"]))

    def test_standalone_also_rejects_tampering_and_missing_rows(self):
        alone = copy.deepcopy(self.base[DOM])
        by_id(alone["EnemyDef"])["RD16-L2"]["attackCount"] = 1
        alone["EnemyDef"] = [r for r in alone["EnemyDef"] if r["id"] != "RD16-N53"]
        alone["EffectDef"] = [r for r in alone["EffectDef"] if r["id"] != "EFF.ENE.N31"]
        rep = validate_tables({DOM: alone})
        self.assertTrue(has_error(rep, f"{EN}/RD16-L2.attackCount", OFFICIAL), rep["errors"])
        self.assertTrue(has_error(rep, f"{EN}/RD16-N53.id", OFFICIAL), rep["errors"])
        self.assertTrue(has_error(rep, f"{EN}/RD16-N31.effectId", "'EFF.ENE.N31'"), rep["errors"])


if __name__ == "__main__":
    unittest.main()
