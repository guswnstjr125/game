#!/usr/bin/env python3
"""IMP-040C (#198) BEA 몬스터·진화 staging 계약과 RD-18 §5·§6.7·§16.2 (D-1~D-6, FIX-01~07) 회귀 테스트.

기대값은 RD-18 부록 §2·§6(ID·이름·유형·HP/ATK/DEF·진화 경로)과 RD-15 R3-A·R3-D(도발·특성 조건·수치·한도·90:10)에서 가져온다.
거부 사례 표는 C# Imp040cBeaMonsterEvolutionDataContractTests와 같다 (C# staging·전체 카탈로그·Python 검증 결과 일치).
런타임 실행(진화 처리, OtherAllyEvolved 발동, 공유 한도 카운터, F18 실행)은 검증하지 않는다 (IMP-044·후속 런타임 책임).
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
MONSTERS = STAGING / "monsters-bea.xlsx"
CARDS = STAGING / "cards-bea.xlsx"
CLASSES = STAGING / "classes.xlsx"
APPENDIX = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

M = "RD15_M_BEA_"
E = "EFF.MON.BEA."
LIFE, DIRECT = "ShieldAbsorbAndExpire", "OwnDirectAttackDamage"
# D-4 공식 공유 키 4종 (RD-18 §6.7 GROUP-01~04)
K1, K2, K3, K4 = ("LIMIT.MON.BEA.TP01_EV05", "LIMIT.MON.BEA.TP02_EV06",
                  "LIMIT.MON.BEA.TP03A_EV07A", "LIMIT.MON.BEA.TP03B_EV07B")
TAUNTS = {"NM08", "TP02", "EV06"}
EXTRA_ATTACKS = {"TP03.B", "EV04", "EV07.B"}


def grant(kind, amount, trig, scope, src=None, **extra):
    spec = dict(kind=kind, applicationMode="Grant", amount=amount, triggerEvent=trig, targetScope=scope, **extra)
    if src is not None:
        spec["sourceFilter"] = src
    return spec


POISON1 = dict(statusId="STATUS_POISON", limitScope="Round", limitCount=1, successRule="ActualPoisonGainAtLeastOne")
SHIELD1 = dict(limitScope="Round", limitCount=1, successRule="ActualShieldGainAtLeastOne")
EXTRA1 = dict(limitScope="Round", limitCount=1, successRule="ExtraAttackGranted")
ATK = "ActualAtkGainAtLeastOne"


def f18(shield: int) -> dict:
    return {"kind": "Composite", "triggerEvent": "OtherAllyEvolved", "targetScope": "EvolvedAlly", "entityCombatLimit": 3,
            "successRule": "BundleTargetBuffed", "limitShareKey": K1,
            "branches": [{"target": "EvolvedAllyBundle", "when": {}, "steps": [
                {"op": "AllyAtkAdd", "to": "EvolvedAlly", "amount": 2, "duration": "EntityOrBattleEnd"},
                {"op": "Shield", "to": "EvolvedAlly", "amount": shield}]}]}


# EXEC-02 §4.2 공식 특성 18종 (D-5 F18, D-6 OwnDirectAttackDamage). 적힌 필드 외에는 행에 없어야 한다.
EFFECTS = {
    "NM05": grant("ApplyStatus", 1, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **POISON1),
    "NM06": grant("Shield", 2, "OnSummon", "Self", LIFE),
    "NM07": grant("Shield", 3, "OnKill", "Self", DIRECT, **SHIELD1),
    "NM09": grant("AllyAtkAdd", 1, "OnKill", "Self", DIRECT, entityCombatLimit=2, successRule=ATK),
    "NM14": grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", LIFE, **SHIELD1),
    "NM15": grant("Shield", 2, "PlayerTurnStart", "EarliestOtherLivingActiveIncompleteAlly", LIFE),
    "TP01": f18(3),
    "TP02": grant("Shield", 4, "PlayerTurnStart", "Self", LIFE, entityCombatLimit=2, successRule="ActualShieldGainAtLeastOne", limitShareKey=K2),
    "TP03.A": grant("AllyAtkAdd", 2, "OnKill", "Self", DIRECT, entityCombatLimit=2, successRule=ATK, limitShareKey=K3),
    "TP03.B": grant("ExtraAttack", 1, "OnKill", "Self", DIRECT, limitShareKey=K4, **EXTRA1),
    "EV01": grant("Shield", 2, "PlayerTurnStart", "Self", LIFE),
    "EV02": grant("AllyAtkAdd", 1, "OnKill", "Self", DIRECT, entityCombatLimit=2, successRule=ATK),
    "EV03": grant("ApplyStatus", 2, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **POISON1),
    "EV04": grant("ExtraAttack", 1, "OnKill", "Self", DIRECT, **EXTRA1),
    "EV05": f18(5),
    "EV06": grant("Shield", 6, "PlayerTurnStart", "Self", LIFE, entityCombatLimit=3, successRule="ActualShieldGainAtLeastOne", limitShareKey=K2),
    "EV07.A": grant("AllyAtkAdd", 2, "OnKill", "Self", DIRECT, entityCombatLimit=2, successRule=ATK, limitShareKey=K3),
    "EV07.B": grant("ExtraAttack", 1, "OnKill", "Self", DIRECT, limitShareKey=K4, **EXTRA1),
}
EFFECT_ORDER = list(EFFECTS)
# 몬스터 행의 직접 특성 (TP03·EV07은 ATK 증가 → 추가 공격 순서의 복수 특성)
MONSTER_TRAITS = {code: code for code in EFFECT_ORDER if "." not in code}
MONSTER_TRAITS.update({"TP03": ["TP03.A", "TP03.B"], "EV07": ["EV07.A", "EV07.B"]})
SHARE_PAIRS = {K1: ("TP01", "EV05"), K2: ("TP02", "EV06"), K3: ("TP03.A", "EV07.A"), K4: ("TP03.B", "EV07.B")}


def appendix_section(prefix: str, section: str) -> list[list[str]]:
    rows, current = [], ""
    for raw in APPENDIX.read_text(encoding="utf-8").splitlines():
        if raw.startswith("## "):
            current = raw
            continue
        if current.startswith(section) and raw.startswith("| `" + prefix):
            rows.append([c.strip() for c in raw.strip().strip("|").split("|")])
    return rows


def appendix_bea_monsters() -> dict[str, dict]:
    return {c[0].strip("`"): {"name": c[1], "type": c[3], "hp": int(c[4]), "atk": int(c[5]), "def": int(c[6])}
            for c in appendix_section(M, "## 2.")}


def appendix_bea_paths() -> dict[str, tuple[str, list[tuple[str, int]]]]:
    """부록 §6 EVO.BEA.* -> (출발, [(결과, 가중치%)]). 단일 결과는 100%로 본다."""
    paths = {}
    for c in appendix_section("EVO.BEA.", "## 6."):
        results = re.findall(r"(RD15_M_BEA_\w+)(?: (\d+)%)?", c[3])
        paths[c[0].strip("`")] = (c[2].strip("`"), [(m, int(w) if w else 100) for m, w in results])
    return paths


def by_id(rows: list[dict]) -> dict[str, dict]:
    return {r["id"]: r for r in rows}


class BeaMonsterDataTests(unittest.TestCase):
    """공식 자료 대조 (T01·T14): 몬스터 26·특성 18·진화 경로 8 = 52행."""

    @classmethod
    def setUpClass(cls):
        cls.t = read_rows(MONSTERS)

    def test_workbook_tables_and_counts(self):
        self.assertEqual(list(self.t), ["AllyMonsterDef", "EvolutionPathDef", "EffectDef"])
        counts = {k: len(v) for k, v in self.t.items()}
        self.assertEqual(counts, {"AllyMonsterDef": 26, "EvolutionPathDef": 8, "EffectDef": 18})
        self.assertEqual(sum(counts.values()), 52)

    def test_monster_rows_match_appendix(self):
        official = appendix_bea_monsters()
        rows = by_id(self.t["AllyMonsterDef"])
        self.assertEqual(list(rows), list(official))
        types: dict[str, int] = {}
        for mid, spec in official.items():
            row = rows[mid]
            types[spec["type"]] = types.get(spec["type"], 0) + 1
            self.assertEqual(row["displayName"], spec["name"], mid)
            self.assertEqual((row["hp"], row["atk"], row["def"]), (spec["hp"], spec["atk"], spec["def"]), mid)
            self.assertEqual(row["classId"], "CLASS.BEA", mid)
            self.assertEqual(row["kind"], "Evolution" if spec["type"] == "진화 전용" else "Normal", mid)
            self.assertNotIn("element", row, mid)
        self.assertEqual(types, {"시작": 1, "일반": 15, "TOP": 3, "진화 전용": 7})
        self.assertEqual(rows[M + "NM02"]["hp"], 6)  # RD-21 PACKAGE-02 변경값

    def test_taunts_match_rd15(self):
        rows = by_id(self.t["AllyMonsterDef"])
        self.assertEqual({mid[len(M):] for mid, r in rows.items() if "taunt" in r}, TAUNTS)
        self.assertTrue(all(r["taunt"] == "Defensive" for r in rows.values() if "taunt" in r))

    def test_monster_trait_references(self):
        for mid, row in by_id(self.t["AllyMonsterDef"]).items():
            expected = MONSTER_TRAITS.get(mid[len(M):])
            if expected is None:
                self.assertFalse({"effectId", "effectIds"} & row.keys(), mid)
            elif isinstance(expected, list):
                self.assertNotIn("effectId", row, mid)
                self.assertEqual(row["effectIds"], [E + e for e in expected], mid)
            else:
                self.assertNotIn("effectIds", row, mid)
                self.assertEqual(row["effectId"], E + expected, mid)
        self.assertEqual(sum(1 for c in MONSTER_TRAITS for _ in ([0] * (2 if isinstance(MONSTER_TRAITS[c], list) else 1))), 18)

    def test_effect_rows_match_contract(self):
        rows = by_id(self.t["EffectDef"])
        self.assertEqual(list(rows), [E + c for c in EFFECT_ORDER])
        for code, spec in EFFECTS.items():
            row = dict(rows[E + code])
            self.assertTrue(row.pop("displayName").strip(), code)
            self.assertEqual(row.pop("id"), E + code)
            self.assertEqual(row, spec, code)
        self.assertEqual({c for c, s in EFFECTS.items() if s["kind"] == "ExtraAttack"}, EXTRA_ATTACKS)
        # D-6: 직접 처치(NM07·EV02)는 직접 공격 처치 출처만 인정한다.
        self.assertEqual(rows[E + "NM07"]["sourceFilter"], DIRECT)
        self.assertEqual(rows[E + "EV02"]["sourceFilter"], DIRECT)

    def test_limit_share_keys_are_exactly_four_pairs(self):
        rows = by_id(self.t["EffectDef"])
        used: dict[str, list[str]] = {}
        for eid, row in rows.items():
            if "limitShareKey" in row:
                used.setdefault(row["limitShareKey"], []).append(eid[len(E):])
        self.assertEqual({k: tuple(v) for k, v in used.items()}, SHARE_PAIRS)
        self.assertEqual(staging.OFFICIAL_LIMIT_SHARE_KEYS,
                         {k: (E + a, E + b, p) for (k, (a, b)), p in
                          zip(SHARE_PAIRS.items(), ("EVO.BEA.05", "EVO.BEA.06", "EVO.BEA.07", "EVO.BEA.07"))})
        # GROUP-02 베히모스: 진화 전 2회, 진화 전후 합산 3회 -> 진화 후 잔여 = 3 - 진화 전 사용
        tp02, ev06 = rows[E + "TP02"]["entityCombatLimit"], rows[E + "EV06"]["entityCombatLimit"]
        self.assertEqual([(used_before, ev06 - used_before) for used_before in range(tp02 + 1)], [(0, 3), (1, 2), (2, 1)])

    def test_paths_match_appendix_and_d1_d3(self):
        rows = by_id(self.t["EvolutionPathDef"])
        official = appendix_bea_paths()
        self.assertEqual(list(rows), list(official))
        for pid, (frm, results) in official.items():
            row = rows[pid]
            self.assertEqual((row["kind"], row["fromMonsterId"], row["requiredRounds"]), ("Evolution", frm, 2), pid)
            self.assertIs(row["requiresActivation"], pid == "EVO.BEA.00", pid)
            if pid == "EVO.BEA.00":
                self.assertEqual(row["outcomes"], [{"monsterId": m, "weight": w} for m, w in results])
                self.assertFalse({"toMonsterId", "weight"} & row.keys())
            else:
                self.assertEqual((row["toMonsterId"], row["weight"]), results[0], pid)
                self.assertNotIn("outcomes", row, pid)

    def test_rng_ranges_follow_outcome_order(self):
        # Core EvolutionCatalog.SelectPath는 등록 순서 누적 가중치로 고른다: 0~89 NM10, 90~99 NM11 (IMP-025B 계약 재사용).
        outcomes = by_id(self.t["EvolutionPathDef"])["EVO.BEA.00"]["outcomes"]
        ranges, low = {}, 0
        for o in outcomes:
            ranges[o["monsterId"]] = (low, low + o["weight"] - 1)
            low += o["weight"]
        self.assertEqual(ranges, {M + "NM10": (0, 89), M + "NM11": (90, 99)})

    def test_evolution_monsters_have_no_cards_or_pools(self):
        cards = read_rows(CARDS)
        evolution = {r["id"] for r in self.t["AllyMonsterDef"] if r["kind"] == "Evolution"}
        self.assertEqual(len(evolution), 7)
        self.assertFalse(evolution & {c.get("monsterId") for c in cards["CardDef"]})
        self.assertFalse(evolution & {e for p in cards["PoolDef"] for e in p["entries"]})


class BeaMonsterStagingTests(unittest.TestCase):
    """staging 단독·결합 검증과 PendingExternal 산술 (T04·T07, EXEC-02 §12)."""

    def test_monsters_alone_pending_28_resolved_35(self):
        report = staging.validate_workbooks([MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        grouped: dict[tuple, int] = {}
        for item in report["pending_external_references"]:
            key = (item["field"], item["owner_domain"])
            grouped[key] = grouped.get(key, 0) + 1
        self.assertEqual(grouped, {("classId", "classes.xlsx"): 26, ("statusId", "statuses-buffs.xlsx"): 2})
        # 내부 해소 35 = 특성 참조 18 + 경로 출발 8 + 단일 결과 7 + outcomes 결과 2
        self.assertEqual(report["resolved_internal_references"], 18 + 8 + 7 + 2)
        self.assertEqual(report["table_counts"], {"AllyMonsterDef": 26, "EffectDef": 18, "EvolutionPathDef": 8})

    def test_cards_classes_with_monsters_resolve_imp039c_references(self):
        report = staging.validate_workbooks([CARDS, CLASSES, MONSTERS])
        self.assertTrue(report["ok"], report["errors"])
        self.assertFalse(any(p["owner_domain"] == "monsters-bea.xlsx" for p in report["pending_external_references"]))

    def test_full_staging_pending_2_resolved_639(self):
        report = staging.validate_workbooks(sorted(STAGING.glob("*.xlsx")))
        self.assertTrue(report["ok"], report["errors"])
        pending = report["pending_external_references"]
        # IMP-040D: 기존 20건 중 HOL 몬스터 19건 전량 해소 → CUR_001 1건만 잔여 (monsters-bea 보류 0건 유지)
        # IMP-039E: CUR_001 해소 → 공통 몬스터(monsters-common.xlsx) 7건만 보류
        # IMP-040E: monsters-common.xlsx 제공으로 공통 몬스터 7건 해소 → 보류 0건
        self.assertEqual(len(pending), 0)
        # IMP-040D: 727 + 19 + classId 19 + statusId 2 + 내부 16 = 783, IMP-039E: + CUR_001 1 + 내부 44 + statusId 8 = 836
        # IMP-040E: 836 + 공통 몬스터 7 + 특성 참조 4 = 847
        self.assertEqual(report["resolved_internal_references"], 727 + 19 + 19 + 2 + 16 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30)  # IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66, IMP-043B: +49, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 내부 해소 +6
        counts = report["table_counts"]
        self.assertEqual((counts["AllyMonsterDef"], counts["EffectDef"], counts["EvolutionPathDef"]), (93 + 7, 183 + 4 + 6 + 2 + 10, 8))  # IMP-041A: 6, IMP-041B: 2


class BeaMonsterMutationTests(unittest.TestCase):
    """잘못된 데이터 거부. 각 사례는 오류 위치(파일/테이블/ID.필드)를 기대한다 (C# Imp040c 테스트와 같은 표)."""

    @classmethod
    def setUpClass(cls):
        cls.base = {"monsters-bea.xlsx": read_rows(MONSTERS), "cards-bea.xlsx": read_rows(CARDS), "classes.xlsx": read_rows(CLASSES)}

    def errors_for(self, edit):
        tables = copy.deepcopy(self.base)
        m = tables["monsters-bea.xlsx"]
        edit(by_id(m["AllyMonsterDef"]), by_id(m["EffectDef"]), by_id(m["EvolutionPathDef"]), tables)
        with tempfile.TemporaryDirectory() as tmp:
            paths = [write_tables(pathlib.Path(tmp) / name, t) for name, t in tables.items()]
            report = staging.validate_workbooks(paths)
        self.assertFalse(report["ok"], "변형 데이터가 통과했습니다")
        return report["errors"]

    def assert_rejects(self, where, edit):
        """where = 'Table/ID.field' 조각. 다른 우연한 오류가 아니라 대상 위치의 오류인지 확인한다."""
        errors = self.errors_for(edit)
        self.assertTrue(any(f"/{where}" in e for e in errors), (where, errors))

    def test_unmodified_baseline_is_valid(self):
        with tempfile.TemporaryDirectory() as tmp:
            paths = [write_tables(pathlib.Path(tmp) / n, t) for n, t in copy.deepcopy(self.base).items()]
            report = staging.validate_workbooks(paths)
        self.assertTrue(report["ok"], report["errors"])

    # --- FIX-01 공식 경로 ID와 다른 유효 경로 교체 ---
    def test_fix01_official_path_swapped_with_other_valid_path(self):
        def swap(m, e, p, t):
            for f in ("fromMonsterId", "toMonsterId"):
                p["EVO.BEA.01"][f], p["EVO.BEA.02"][f] = p["EVO.BEA.02"][f], p["EVO.BEA.01"][f]
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.fromMonsterId", swap)
        self.assert_rejects("EvolutionPathDef/EVO.BEA.02.toMonsterId", swap)
        self.assert_rejects("EvolutionPathDef/EVO.BEA.08.id", lambda m, e, p, t: t["monsters-bea.xlsx"]["EvolutionPathDef"].append(
            dict(p["EVO.BEA.03"], id="EVO.BEA.08")))

    # --- D-1 90/10 순서·가중치 ---
    def test_d1_outcome_order_and_weights(self):
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes", lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"].reverse())
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes", lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"][0].update(weight=80))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes[1].weight", lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"][1].update(weight=0))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes", lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"].pop())
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes[1].monsterId",
                            lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"][1].update(monsterId=M + "NM10"))

    # --- FIX-02 outcomes와 기존 형식 혼용·부분 필드 ---
    def test_fix02_mixed_and_partial_formats(self):
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.toMonsterId", lambda m, e, p, t: p["EVO.BEA.00"].update(toMonsterId=M + "NM10"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.weight", lambda m, e, p, t: p["EVO.BEA.00"].update(weight=100))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.outcomes", lambda m, e, p, t: p["EVO.BEA.01"].update(
            outcomes=[{"monsterId": M + "EV01", "weight": 50}, {"monsterId": M + "EV02", "weight": 50}]))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.weight", lambda m, e, p, t: p["EVO.BEA.01"].pop("weight"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.toMonsterId", lambda m, e, p, t: p["EVO.BEA.01"].pop("toMonsterId"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.outcomes[0]", lambda m, e, p, t: p["EVO.BEA.00"]["outcomes"][0].update(note="x"))

    # --- D-2 Normal 결과 예외 오용, 잘못된 출발·결과 종류 ---
    def test_d2_normal_outcome_misuse_and_wrong_kinds(self):
        self.assert_rejects("EvolutionPathDef/EVO.BEA.03.toMonsterId", lambda m, e, p, t: p["EVO.BEA.03"].update(toMonsterId=M + "NM15"))

        def normal_outcomes(m, e, p, t):
            row = p["EVO.BEA.03"]
            row.pop("toMonsterId")
            row.pop("weight")
            row["outcomes"] = [{"monsterId": M + "NM14", "weight": 50}, {"monsterId": M + "NM15", "weight": 50}]
        self.assert_rejects("EvolutionPathDef/EVO.BEA.03.outcomes[0].monsterId", normal_outcomes)
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.fromMonsterId", lambda m, e, p, t: p["EVO.BEA.01"].update(fromMonsterId=M + "EV02"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.04.toMonsterId", lambda m, e, p, t: p["EVO.BEA.04"].update(toMonsterId="RD15_M_ELE_FS01"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.kind", lambda m, e, p, t: p["EVO.BEA.01"].update(kind="Fusion"))

    # --- D-3 requiredRounds·requiresActivation ---
    def test_d3_stage_fields(self):
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.requiredRounds", lambda m, e, p, t: p["EVO.BEA.01"].update(requiredRounds=3))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.01.requiredRounds", lambda m, e, p, t: p["EVO.BEA.01"].update(requiredRounds=0))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.02.requiredRounds", lambda m, e, p, t: p["EVO.BEA.02"].pop("requiredRounds"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.05.requiresActivation", lambda m, e, p, t: p["EVO.BEA.05"].update(requiresActivation=True))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.requiresActivation", lambda m, e, p, t: p["EVO.BEA.00"].pop("requiresActivation"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.06.requiresActivation", lambda m, e, p, t: p["EVO.BEA.06"].update(requiresActivation="false"))

    # --- FIX-06 중복 경로·결과 누락 ---
    def test_fix06_duplicate_paths_and_missing_results(self):
        self.assert_rejects("EvolutionPathDef/EVO.BEA.03.id", lambda m, e, p, t: t["monsters-bea.xlsx"]["EvolutionPathDef"].remove(p["EVO.BEA.03"]))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.02.toMonsterId", lambda m, e, p, t: p["EVO.BEA.02"].update(toMonsterId=M + "EV01"))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.04.fromMonsterId", lambda m, e, p, t: p["EVO.BEA.04"].update(fromMonsterId=M + "NM12"))

    # --- FIX-06 Evolution 몬스터 카드·풀 참조 ---
    def test_fix06_evolution_monster_card_and_pool_references(self):
        def card(m, e, p, t):
            by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_NM10"]["monsterId"] = M + "EV01"
        self.assert_rejects("CardDef/RD15_C_BEA_NM10.monsterId", card)

        def pool(m, e, p, t):
            by_id(t["cards-bea.xlsx"]["PoolDef"])["POOL.CLASS.BEA"]["entries"].append(M + "EV01")
        self.assert_rejects("PoolDef/POOL.CLASS.BEA.entries", pool)

    # --- FIX-06 SEED 경로 오연결 ---
    def test_fix06_seed_path_binding(self):
        def seed(path_id):
            def edit(m, e, p, t):
                by_id(t["classes.xlsx"]["EffectDef"])["EFF.BEA.SEED"]["branches"][0]["steps"][0]["pathId"] = path_id
            return edit
        self.assert_rejects("EffectDef/EFF.BEA.SEED.branches[0].steps[0].pathId", seed("EVO.BEA.01"))
        self.assert_rejects("EffectDef/EFF.BEA.SEED.branches[0].steps[0].pathId",
                            lambda m, e, p, t: p["EVO.BEA.00"].update(requiresActivation=False))
        self.assert_rejects("EvolutionPathDef/EVO.BEA.00.fromMonsterId", lambda m, e, p, t: p["EVO.BEA.00"].update(fromMonsterId=M + "NM01"))

    # --- D-4·FIX-03 공유 키·소유 몬스터·한도 교체 ---
    def test_fix03_share_key_owner_and_limit_swaps(self):
        def swap_keys(m, e, p, t):
            e[E + "TP01"]["limitShareKey"], e[E + "TP02"]["limitShareKey"] = K2, K1
        self.assert_rejects("EffectDef/EFF.MON.BEA.TP01.limitShareKey", swap_keys)
        self.assert_rejects("EffectDef/EFF.MON.BEA.TP02.limitShareKey", lambda m, e, p, t: e[E + "TP02"].update(limitShareKey="LIMIT.MON.BEA.X"))
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV07.B.limitShareKey", lambda m, e, p, t: e[E + "EV07.B"].pop("limitShareKey"))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM09.limitShareKey", lambda m, e, p, t: e[E + "NM09"].update(limitShareKey=K3))
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV06.entityCombatLimit", lambda m, e, p, t: e[E + "EV06"].update(entityCombatLimit=2))
        self.assert_rejects("EffectDef/EFF.MON.BEA.TP02.entityCombatLimit", lambda m, e, p, t: e[E + "TP02"].update(entityCombatLimit=3))
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV07.B.limitCount", lambda m, e, p, t: e[E + "EV07.B"].update(limitCount=2))

        def move_owner(m, e, p, t):
            m[M + "TP01"]["effectId"], m[M + "NM14"]["effectId"] = E + "NM14", E + "TP01"
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_TP01.effectId", move_owner)
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV05.limitShareKey", move_owner)

    # --- D-5·FIX-04 F18 다른 패밀리·형태 우회 ---
    def test_fix04_f18_family_and_shape_bypass(self):
        tp = E + "TP01"
        self.assert_rejects(f"EffectDef/{tp}.kind", lambda m, e, p, t: e[tp].update(kind="Shield", applicationMode="Grant", amount=3))
        self.assert_rejects(f"EffectDef/{tp}.branches", lambda m, e, p, t: e[tp]["branches"][0].update(target="FusionResultBundle", limit="OncePerEntity"))
        self.assert_rejects(f"EffectDef/{tp}.branches", lambda m, e, p, t: e[tp]["branches"][0].update(target="SelectedEvolvedAlly"))
        self.assert_rejects(f"EffectDef/{tp}.branches[0]", lambda m, e, p, t: e[tp]["branches"][0].update(limit="OncePerEntity"))

        def split(m, e, p, t):
            e[tp].clear()
            e[tp].update(id=tp, displayName="숲의 군주", **grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", LIFE,
                                                               entityCombatLimit=3, successRule="ActualShieldGainAtLeastOne", limitShareKey=K1))
            t["monsters-bea.xlsx"]["EffectDef"].append(dict(id=tp + ".B", displayName="숲의 군주 ATK", **grant(
                "AllyAtkAdd", 2, "OtherAllyEvolved", "EvolvedAlly", entityCombatLimit=3, successRule=ATK, limitShareKey=K1)))
            m[M + "TP01"].pop("effectId")
            m[M + "TP01"]["effectIds"] = [tp, tp + ".B"]
        self.assert_rejects(f"EffectDef/{tp}.kind", split)
        self.assert_rejects(f"EffectDef/{tp}.B.limitShareKey", split)

    # --- D-5 F18 수치·순서·발동 조건 ---
    def test_d5_f18_values_order_trigger(self):
        ev = E + "EV05"

        def steps(e):
            return e[ev]["branches"][0]["steps"]
        self.assert_rejects(f"EffectDef/{ev}.branches[0].steps", lambda m, e, p, t: steps(e).reverse())
        self.assert_rejects(f"EffectDef/{ev}.branches[0].steps[1].amount", lambda m, e, p, t: steps(e)[1].update(amount=3))
        self.assert_rejects(f"EffectDef/{ev}.branches[0].steps[0].amount", lambda m, e, p, t: steps(e)[0].update(amount=3))
        self.assert_rejects(f"EffectDef/{ev}.branches[0].steps[0].duration", lambda m, e, p, t: steps(e)[0].update(duration="RoundEnd"))
        self.assert_rejects(f"EffectDef/{ev}.branches[0].steps[1].to", lambda m, e, p, t: steps(e)[1].update(to="Self"))
        self.assert_rejects(f"EffectDef/{ev}.triggerEvent", lambda m, e, p, t: e[ev].update(triggerEvent="FusionResultPlaced"))
        self.assert_rejects(f"EffectDef/{ev}.targetScope", lambda m, e, p, t: e[ev].update(targetScope="Self"))
        self.assert_rejects(f"EffectDef/{ev}.entityCombatLimit", lambda m, e, p, t: e[ev].update(entityCombatLimit=2))
        self.assert_rejects(f"EffectDef/{ev}.successRule", lambda m, e, p, t: e[ev].update(successRule="ActualShieldGainAtLeastOne"))

    # --- FIX-05 공식 도발·ExtraAttack·특성 목록 ---
    def test_fix05_official_taunt_extra_attack_trait_lists(self):
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_NM08.taunt", lambda m, e, p, t: m[M + "NM08"].pop("taunt"))
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_NM01.taunt", lambda m, e, p, t: m[M + "NM01"].update(taunt="Defensive"))
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_EV07.kind", lambda m, e, p, t: m[M + "EV07"].update(kind="Normal"))
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_TP03.effectIds", lambda m, e, p, t: m[M + "TP03"]["effectIds"].reverse())
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_SM01.effectId", lambda m, e, p, t: m[M + "SM01"].update(effectId=E + "NM06"))
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV04.limitCount", lambda m, e, p, t: e[E + "EV04"].update(limitCount=2))
        self.assert_rejects("EffectDef/EFF.MON.BEA.EV04.triggerEvent", lambda m, e, p, t: e[E + "EV04"].update(triggerEvent="OnAttack"))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM07.sourceFilter", lambda m, e, p, t: e[E + "NM07"].update(sourceFilter=LIFE))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM15.targetScope", lambda m, e, p, t: e[E + "NM15"].update(targetScope="OtherAllyOne"))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM05.amount", lambda m, e, p, t: e[E + "NM05"].update(amount=2))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM06.limitScope", lambda m, e, p, t: e[E + "NM06"].update(limitScope="Round", limitCount=1))
        self.assert_rejects("EffectDef/EFF.MON.BEA.NM99.id", lambda m, e, p, t: t["monsters-bea.xlsx"]["EffectDef"].append(
            dict(e[E + "NM06"], id=E + "NM99")))

    # --- 다른 클래스 및 잘못된 효과 참조 (기존 7개 효과 참조 테이블 제한 유지) ---
    def test_other_class_and_wrong_effect_references(self):
        self.assert_rejects("AllyMonsterDef/RD15_M_BEA_NM05.effectId", lambda m, e, p, t: m[M + "NM05"].update(classId="CLASS.ELE"))
        for code in ("TP01", "TP02", "TP03.B"):
            def card(m, e, p, t, code=code):
                by_id(t["cards-bea.xlsx"]["CardDef"])["RD15_C_BEA_SK01"]["effectId"] = E + code
            self.assert_rejects("CardDef/RD15_C_BEA_SK01.effectId", card)


class BeaMonsterOnlyRelicNodeSourceTests(unittest.TestCase):
    """FIX-05: 유물·노드 버프가 BEA 몬스터 특성 전용 효과(F18·limitShareKey·ExtraAttack)를 참조하면 거부한다 (C# 같은 표)."""

    MONSTER_ONLY = ("TP01", "TP02", "EV04")
    SOURCES = (("relics.xlsx", "RelicDef", "RD17-N01"), ("statuses-buffs.xlsx", "NodeBuffDef", "NB.ALLY_ATK"))

    @classmethod
    def setUpClass(cls):
        cls.base = {p.name: read_rows(p) for p in sorted(STAGING.glob("*.xlsx"))}

    def test_monster_only_effects_rejected_from_relics_and_nodes(self):
        for file, table, rec_id in self.SOURCES:
            for code in self.MONSTER_ONLY:
                with self.subTest(table=table, effect=code):
                    tables = copy.deepcopy(self.base)
                    by_id(tables[file][table])[rec_id]["effectId"] = E + code
                    with tempfile.TemporaryDirectory() as tmp:
                        report = staging.validate_workbooks([write_tables(pathlib.Path(tmp) / n, t) for n, t in tables.items()])
                    expected = f"{file}/{table}/{rec_id}.effectId: 몬스터 특성 전용 효과 '{E + code}'"
                    self.assertTrue(any(e.startswith(expected) for e in report["errors"]), (expected, report["errors"]))


if __name__ == "__main__":
    unittest.main()
