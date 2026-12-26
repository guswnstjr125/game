#!/usr/bin/env python3
"""MS-05 도메인별 staging Excel(.xlsx) 정적 검증기 (RD-18 §16, IMP-043A A-01~A-06).

사용법:
  python3 tools/check_catalog_staging.py --input DarkLegion/CatalogStaging/relics.xlsx
  python3 tools/check_catalog_staging.py --dir DarkLegion/CatalogStaging

주의:
- 본 검증기는 도메인 staging 단위 검증 전용이며, 16종 전체 공식 카탈로그 검증
  (export_game_data.py --catalog / DarkLegion.CatalogCheck / OfficialCatalogGate / check_design.py r17)을
  대체하거나 완화하지 않는다.
- 수식·오류 셀, 소유권 충돌, 중복 ID, 동일 도메인 누락 참조, 미등록 외부 참조, 유물 12종 공식 의미 위반은 즉시 실패한다.
- RD-18 부록 등록표에 존재하는 타 도메인 미완성 참조만 TrackedPendingExternal로 명시 추적한다.
"""
from __future__ import annotations

import argparse
import json
import pathlib
import re
import sys

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
APPENDIX_PATH = ROOT / "docs" / "redesign" / "RD-18_부록_콘텐츠_ID_등록표.md"

sys.path.insert(0, str(ROOT / "tools"))
import export_game_data as exporter  # noqa: E402
import trap_catalog_rules as traps  # noqa: E402

DOMAIN_SPECS = {
    "classes.xlsx": ("IMP-038", {"ClassDef", "CardDef", "EffectDef", "PoolDef"}),
    "cards-nec.xlsx": ("IMP-039A", {"CardDef", "EffectDef", "PoolDef"}),
    "cards-ele.xlsx": ("IMP-039B", {"CardDef", "EffectDef", "PoolDef"}),
    "cards-bea.xlsx": ("IMP-039C", {"CardDef", "EffectDef", "PoolDef"}),
    "cards-hol.xlsx": ("IMP-039D", {"CardDef", "EffectDef", "PoolDef"}),
    "cards-common.xlsx": ("IMP-039E", {"CardDef", "EffectDef", "PoolDef"}),
    "monsters-nec.xlsx": ("IMP-040A", {"AllyMonsterDef", "EffectDef"}),
    "monsters-ele.xlsx": ("IMP-040B", {"AllyMonsterDef", "FusionRecipeDef", "EffectDef"}),
    "monsters-bea.xlsx": ("IMP-040C", {"AllyMonsterDef", "EvolutionPathDef", "EffectDef"}),
    "monsters-hol.xlsx": ("IMP-040D", {"AllyMonsterDef", "EffectDef"}),
    "monsters-common.xlsx": ("IMP-040E", {"AllyMonsterDef", "EffectDef"}),
    "enemies.xlsx": ("IMP-041A", {"EnemyDef", "EffectDef"}),
    "bosses.xlsx": ("IMP-041B", {"EnemyDef", "BossPatternDef", "EffectDef"}),
    "encounters.xlsx": ("IMP-041C", {"EncounterDef"}),
    "statuses-buffs.xlsx": ("IMP-042", {"StatusDef", "FloorEffectDef", "NodeBuffDef", "PoolDef", "EffectDef"}),
    "relics.xlsx": ("IMP-043A", {"RelicDef", "EffectDef", "PoolDef"}),
    "run-events.xlsx": ("IMP-043B", {"EventDef", "MapSlotTemplate", "EffectDef", "PoolDef"}),
}

START_DECK_CARDS = {
    "RD15_C_NEC_SM01", "RD15_C_ELE_SM01", "RD15_C_BEA_SM01", "RD15_C_HOL_SM01",
    "RD15_C_NEC_SS01", "RD15_C_ELE_SS01", "RD15_C_BEA_SS01", "RD15_C_HOL_SS01",
    "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03",
}
START_SKILL_EFFECTS = {
    "EFF.NEC.BLOOD_MARK", "EFF.ELE.IMBUE", "EFF.BEA.SEED", "EFF.HOL.LIGHT",
    "EFF.DAMAGE.BASE3", "EFF.SHIELD.ALLY4", "EFF.ATK.ROUND1",
}

APPROVED_EFFECT_KINDS = {
    "Damage", "DirectAttackModify", "Shield", "Heal", "CrystalRefund", "CrystalGain",
    "Draw", "Discard", "Exhaust", "ApplyStatus", "RemoveStatus", "CreateToken", "AllyAtkAdd",
    "ShopRefreshFree", "IncomingFlatReduction", "ExtraAttack", "CardCostReduction",
}
APPROVED_APP_MODES = {"Grant", "ModifyDelta"}
APPROVED_LIMIT_SCOPES = {"None", "Round", "Combat", "Visit", "OriginalCard"}
APPROVED_HANDLERS = {
    "Sacrifice", "Fusion", "Evolution", "Revive", "Execute", "BossPhase", "CreateBattleCurse", "CrusadePressure",
}
LEGACY_PREFIXES = ("REL_", "NEC_MON_", "ELE_MON_", "BEA_MON_", "HOL_MON_")
# RD-18 §6·§7·§11 (FIX-QA-05 #379, IMP-042 PM-CHECK-01 이행): 상태이상·층 효과·노드 버프 행 판정.
# C# DataSchemaValidator(전체 스키마)와 CatalogStagingValidator(staging)의 같은 이름 집합·상수와 같다.
APPROVED_STATUS_KINDS = {"Burn", "Poison", "Weak", "Vulnerable", "Shield", "Bind", "Stun", "CannotHeal"}
FLOOR_EFFECT_KINDS = {"FloorDebuff", "FloorRule"}
NODE_BUFF_KINDS = {"NodeBuff"}
# PMD-A14-1: maxStacks는 선택 필드다. 있으면 1 이상 정수이고 Burn·Poison은 20, Shield는 99다 (RD-18 §11, RD-10 S02).
STATUS_FIXED_MAX_STACKS = {"Burn": 20, "Poison": 20, "Shield": 99}
FLOOR_COUNT = 5
NODE_BUFF_POOL_ID = "POOL.NODE_BUFF"
NODE_BUFF_FORBIDDEN_FIELDS = ("classId", "durationProbs", "effectIds")
# PMD-A14-2 (RD-18 §6.17·§7): 공식 노드 버프 3종의 효과 ID·효과 kind·수치. NodeBuffDef.value와 EffectDef.amount는
# 각각 이 수치와 같아야 한다. 공식 3종 밖의 노드 버프로 일반화하지 않는다.
OFFICIAL_NODE_BUFF_EFFECTS = {
    "NB.ALLY_ATK": ("EFF.NB.ALLY_ATK", "AllyAtkAdd", 1),
    "NB.FIRST_CRYSTAL": ("EFF.NB.FIRST_CRYSTAL", "CrystalGain", 1),
    "NB.PLAYER_SHIELD": ("EFF.NB.PLAYER_SHIELD", "Shield", 4),
}
ALLY_MONSTER_KINDS = {"Normal", "Token", "Fusion", "Evolution"}
FORBIDDEN_IDS = {"STATUS_TAUNT", "RD15_C_G20", "RD15_C_G21", "RD15_C_G24"}
UNAPPROVED_TARGET_ALIASES = {
    "target", "targets", "targetKind", "targetType", "healTarget", "recipient",
    "unitTarget", "monsterTarget", "allyTarget", "side", "affectsAllies", "affectsMonsters",
}

OFFICIAL_CLASS_STARTER_RELICS = {
    "CLASS.NEC": "RD17-S01",
    "CLASS.ELE": "RD17-S02",
    "CLASS.BEA": "RD17-S03",
    "CLASS.HOL": "RD17-S04",
}

OFFICIAL_RELIC_SPECS = {
    "RD17-S01": ("Starter", None, "EFF.RELIC.S01", "CardCostReduction", "Grant", 1, "AllyDeathOrSacrifice", "NextPaidMonsterSummon", "AllyMonsterIncludingToken", "Combat", 1, "DiscountAppliedToSummonSuccess", None, None, None, None, None, None, None, None),
    "RD17-S02": ("Starter", None, "EFF.RELIC.S02", "CrystalGain", "Grant", 1, "ElementTransformOrFusionSucceeded", "PlayerNextTurnCrystal", "TransformOrFusionNotBurn", "Combat", 1, "NextTurnCrystalReserved", None, None, None, None, None, None, None, None),
    "RD17-S03": ("Starter", None, "EFF.RELIC.S03", "Draw", "Grant", 1, "EnemyActualHpDamageAfterHit", "PlayerHandDrawnCard", "DirectAttackOrDirectDamageTrapOnly", "Combat", 1, "CardEnteredHand", None, None, None, None, 1, 1, 3, None),
    "RD17-S04": ("Starter", None, "EFF.RELIC.S04", "Heal", "Grant", 4, "AfterAllAllyHealOrReviveResolved", "MostDamagedHealableAllyTieByOrder", "AllyHealOrReviveNotSelfRelic", "Combat", 1, "ActualHealOrShieldAtLeastOne", None, None, None, None, None, None, None, "Shield"),
    "RD17-N01": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N01", "Shield", "Grant", 4, "BattleStartAfterCrusadePressure", "Player", "System", "Combat", 1, "ActualShieldGainAtLeastOne", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N02": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N02", "CrystalRefund", "Grant", 1, "CardCrystalPaidConfirmed", "PlayerCurrentTurnCrystal", "PaidCardCostGtZero", "Combat", 1, "ActualCrystalRefundAtLeastOne", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N03": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N03", "Draw", "Grant", 1, "CardPlayConfirmed", "PlayerHand", "AnyConfirmedCardPlay", "Combat", 1, "CardEnteredHand", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N04": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N04", "DirectAttackModify", "ModifyDelta", 1, "AllyDirectAttackBaseDamage", "AttackBaseDamage", "AllyDirectAttackOnly", "Round", 1, "BaseDamageModifierApplied", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N05": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N05", "Shield", "ModifyDelta", 1, "CardShieldGrant", "PlayerOrFirstEligibleAlly", "CardSkillOrSummonOnly", "Round", 1, "ActualShieldDeltaAtLeastOne", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N06": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N06", "ApplyStatus", "ModifyDelta", 1, "AllyPoisonGrant", "PoisonGrantEvent", "AllyPoisonSourceOnly", "Combat", 1, "ActualPoisonDeltaAtLeastOne", [1, 2, 3, 4, 5], "STATUS_POISON", None, None, None, None, None, None),
    "RD17-N07": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N07", "Draw", "Grant", 1, "AllyDamageDeath", "PlayerHand", "DamageDeathNotSacrifice", "Combat", 1, "CardEnteredHand", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-N08": ("Normal", "POOL.RELIC.NORMAL", "EFF.RELIC.N08", "ShopRefreshFree", "Grant", 0, "ShopRefresh", "UnsoldShopSlots", "OfficialShopVisit", "Visit", 1, "ShopRefreshExecuted", [1, 2, 3, 4, 5], None, None, None, None, None, None, None),
    "RD17-B01": ("Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B01", "IncomingFlatReduction", "ModifyDelta", 1, "IncomingFormulaDamage", "PlayerOrAllyIncomingHit", "EnemyFormulaHitOnly", "Combat", 1, "FlatReductionApplied", [1, 2, 3, 4], None, None, 1, None, None, None, None),
    "RD17-B02": ("Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B02", "RemoveStatus", "Grant", 1, "BeforeAllyPoisonTick", "HighestPoisonAllyTieByOrder", "AllyPoisonStackGtZero", "Combat", 1, "ActualPoisonReducedByOne", [1], "STATUS_POISON", None, None, None, None, None, None),
    "RD17-B03": ("Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B03", "Exhaust", "Grant", 1, "BattleCreatedCurseEnterDiscard", "CreatedCurseCard", "BattleCreatedCur001Only", "Combat", 1, "CurseCardExhausted", [1, 2], None, "CUR_001", None, None, None, None, None),
    "RD17-B04": ("Boss", "POOL.RELIC.BOSS", "EFF.RELIC.B04", "Shield", "Grant", 4, "BeforeEnemyAreaDamage", "Player", "EnemyAreaDamageAlivePlayer", "Combat", 1, "ActualShieldGainAtLeastOne", [1, 2, 3, 4], None, None, None, None, None, None, None),
}
OFFICIAL_RELIC_SPECS_BY_EFFECT = {spec[2]: (rid, spec) for rid, spec in OFFICIAL_RELIC_SPECS.items()}


def load_official_registry(appendix_path: pathlib.Path = APPENDIX_PATH) -> dict[str, str]:
    """RD-18 부록 등록표에서 공식 정적 ID -> StaticContentKind 매핑을 읽는다."""
    text = appendix_path.read_text(encoding="utf-8")
    registry: dict[str, str] = {}
    section = ""
    code_re = re.compile(r"`([^`]+)`")
    for raw in text.splitlines():
        line = raw.strip()
        if line.startswith("## ") or line.startswith("### "):
            section = line
            continue
        if not line.startswith("|") or line.startswith("|---") or "정식 ID" in line or "유물 ID" in line:
            continue
        cols = [c.strip() for c in line.strip("|").split("|")]
        if not cols:
            continue
        m0 = code_re.search(cols[0])
        if not m0:
            continue
        first_id = m0.group(1)
        if section.startswith(("## 1.", "### 1.1")):
            registry[first_id] = "Card"
            if len(cols) >= 6:
                for tok in code_re.findall(cols[5]):
                    if tok.startswith("EFF."):
                        registry[tok] = "Effect"
        elif section.startswith("## 2."):
            registry[first_id] = "Token" if "토큰" in line else "AllyMonster"
        elif section.startswith("## 3."):
            registry[first_id] = "Enemy"
        elif section.startswith("### 3.1"):
            registry[first_id] = "Effect"
        elif section.startswith("### 3.2"):
            registry[first_id] = "BossPattern" if first_id.startswith("BP.") else "Effect"
        elif section.startswith("## 4."):
            registry[first_id] = "Encounter"
        elif section.startswith("### 5.1"):
            registry[first_id] = "Relic"
            if len(cols) >= 2:
                m1 = code_re.search(cols[1])
                if m1:
                    registry[m1.group(1)] = "Effect"
        elif section.startswith("## 5."):
            registry[first_id] = "Relic"
        elif section.startswith("## 6."):
            registry[first_id] = "FusionRecipe" if first_id.startswith("FUS.") else "EvolutionPath"
        elif section.startswith("## 7."):
            if first_id.startswith("CLASS."):
                registry[first_id] = "Class"
            elif first_id.startswith("STATUS_"):
                registry[first_id] = "Status"
            elif first_id.startswith("FD."):
                registry[first_id] = "FloorEffect"
            elif first_id.startswith("EVT_"):
                registry[first_id] = "Event"
            elif first_id.startswith("NODE."):
                registry[first_id] = "MapSlotTemplate"
            elif first_id.startswith("POOL."):
                registry[first_id] = "Pool"
        elif section.startswith("## 8."):
            registry[first_id] = "NodeBuff"
    return registry


def resolve_row_owner(table: str, record_id: str) -> str | None:
    if table == "RelicDef":
        return "relics.xlsx"
    if table in ("StatusDef", "FloorEffectDef", "NodeBuffDef"):
        return "statuses-buffs.xlsx"
    if table == "ClassDef":
        return "classes.xlsx"
    if table == "EncounterDef":
        return "encounters.xlsx"
    if table == "BossPatternDef":
        return "bosses.xlsx"
    if table == "FusionRecipeDef":
        return "monsters-ele.xlsx"
    if table == "EvolutionPathDef":
        return "monsters-bea.xlsx"
    if table in ("EventDef", "MapSlotTemplate"):
        return "run-events.xlsx"
    if table == "CardDef":
        if record_id in START_DECK_CARDS:
            return "classes.xlsx"
        if record_id.startswith("RD15_C_NEC_"):
            return "cards-nec.xlsx"
        if record_id.startswith("RD15_C_ELE_"):
            return "cards-ele.xlsx"
        if record_id.startswith("RD15_C_BEA_"):
            return "cards-bea.xlsx"
        if record_id.startswith("RD15_C_HOL_"):
            return "cards-hol.xlsx"
        if record_id.startswith(("RD15_C_COM_", "RD15_C_G", "CUR_")):
            return "cards-common.xlsx"
        return None
    if table == "AllyMonsterDef":
        if record_id.startswith("RD15_M_NEC_"):
            return "monsters-nec.xlsx"
        if record_id.startswith("RD15_M_ELE_"):
            return "monsters-ele.xlsx"
        if record_id.startswith("RD15_M_BEA_"):
            return "monsters-bea.xlsx"
        if record_id.startswith("RD15_M_HOL_"):
            return "monsters-hol.xlsx"
        if record_id.startswith("RD15_M_G"):
            return "monsters-common.xlsx"
        return None
    if table == "EnemyDef":
        if record_id.startswith("RD16-B"):
            return "bosses.xlsx"
        if record_id.startswith(("RD16-N", "RD16-L")):
            return "enemies.xlsx"
        return None
    if table == "EffectDef":
        if record_id in START_SKILL_EFFECTS:
            return "classes.xlsx"
        if record_id.startswith("EFF.RELIC."):
            return "relics.xlsx"
        if record_id.startswith("EFF.NB."):
            return "statuses-buffs.xlsx"
        if record_id.startswith("EFF.EVT."):
            return "run-events.xlsx"
        if record_id.startswith("EFF.MON.NEC."):
            return "monsters-nec.xlsx"
        if record_id.startswith("EFF.MON.ELE."):
            return "monsters-ele.xlsx"
        if record_id.startswith("EFF.MON.BEA."):
            return "monsters-bea.xlsx"
        if record_id.startswith("EFF.MON.HOL."):
            return "monsters-hol.xlsx"
        if record_id.startswith("EFF.MON.COM."):
            return "monsters-common.xlsx"
        if record_id.startswith("EFF.ENE."):
            return "enemies.xlsx"
        if record_id.startswith("EFF.BOSS."):
            return "bosses.xlsx"
        if record_id.startswith("EFF.NEC."):
            return "cards-nec.xlsx"
        if record_id.startswith("EFF.ELE."):
            return "cards-ele.xlsx"
        if record_id.startswith("EFF.BEA."):
            return "cards-bea.xlsx"
        if record_id.startswith("EFF.HOL."):
            return "cards-hol.xlsx"
        if record_id.startswith(("EFF.COM.", "EFF.CUR_")):
            return "cards-common.xlsx"
        return None
    if table == "PoolDef":
        if record_id in ("POOL.RELIC.NORMAL", "POOL.RELIC.BOSS"):
            return "relics.xlsx"
        if record_id == "POOL.NODE_BUFF":
            return "statuses-buffs.xlsx"
        if record_id.startswith("POOL.START."):
            return "classes.xlsx"
        if record_id in ("POOL.CLASS.NEC", "POOL.TOP.NEC"):
            return "cards-nec.xlsx"
        if record_id in ("POOL.CLASS.ELE", "POOL.TOP.ELE"):
            return "cards-ele.xlsx"
        if record_id in ("POOL.CLASS.BEA", "POOL.TOP.BEA"):
            return "cards-bea.xlsx"
        if record_id in ("POOL.CLASS.HOL", "POOL.TOP.HOL"):
            return "cards-hol.xlsx"
        if record_id == "POOL.COMMON":
            return "cards-common.xlsx"
    return None


def resolve_external_owner(target_id: str, expected_kind: str) -> str:
    if expected_kind == "EvolutionPath":
        return resolve_row_owner("EvolutionPathDef", target_id) or "external-domain"
    if expected_kind == "FusionRecipe":
        return resolve_row_owner("FusionRecipeDef", target_id) or "external-domain"
    if expected_kind == "Class":
        return "classes.xlsx"
    if expected_kind in ("Status", "FloorEffect", "NodeBuff"):
        return "statuses-buffs.xlsx"
    if expected_kind == "Relic":
        return "relics.xlsx"
    if expected_kind == "Card":
        return resolve_row_owner("CardDef", target_id) or "cards-common.xlsx"
    if expected_kind in ("AllyMonster", "Token"):
        return resolve_row_owner("AllyMonsterDef", target_id) or "monsters-common.xlsx"
    if expected_kind == "Enemy":
        return resolve_row_owner("EnemyDef", target_id) or "enemies.xlsx"
    if expected_kind == "BossPattern":
        return "bosses.xlsx"
    if expected_kind == "Encounter":
        return "encounters.xlsx"
    if expected_kind in ("Event", "MapSlotTemplate"):
        return "run-events.xlsx"
    if expected_kind == "Pool":
        return resolve_row_owner("PoolDef", target_id) or "run-events.xlsx"
    if expected_kind == "Effect":
        return resolve_row_owner("EffectDef", target_id) or "unknown-effect-owner"
    return "external-domain"


def is_legacy_or_forbidden(record_id: str) -> bool:
    return record_id in FORBIDDEN_IDS or record_id.startswith(LEGACY_PREFIXES)


def static_kind_for(table: str, row_kind: str) -> str | None:
    mapping = {
        "ClassDef": "Class",
        "CardDef": "Card",
        "AllyMonsterDef": "Token" if row_kind == "Token" else "AllyMonster",
        "EnemyDef": "Enemy",
        "BossPatternDef": "BossPattern",
        "EncounterDef": "Encounter",
        "StatusDef": "Status",
        "FloorEffectDef": "FloorEffect",
        "RelicDef": "Relic",
        "EffectDef": "Effect",
        "EvolutionPathDef": "EvolutionPath",
        "FusionRecipeDef": "FusionRecipe",
        "PoolDef": "Pool",
        "EventDef": "Event",
        "MapSlotTemplate": "MapSlotTemplate",
        "NodeBuffDef": "NodeBuff",
    }
    return mapping.get(table)


COMPOSITE_ELEMENTS = ("Fire", "Water", "Wind", "Earth")
COMPOSITE_ELEMENT_SUBJECTS = ("TransformableElemental", "ElementEnhancementEligible")
COMPOSITE_SUBJECTS = (*COMPOSITE_ELEMENT_SUBJECTS, "UnseededYoungWolf", "Other", "Traitless")
COMPOSITE_FAMILIES = (
    {(None, None, None)},
    {(None, "Full", None), (None, "BelowMax", None)},
    {("Traitless", None, None)},
    {("UnseededYoungWolf", None, None), ("Other", None, None)},
    {(subject, None, element) for subject in COMPOSITE_ELEMENT_SUBJECTS for element in COMPOSITE_ELEMENTS},
)
COMPOSITE_DEATH_TARGETS = {
    "DirectAttackCounter": "RecordedDefender",
    "EnemyDirectAttack": "RecordedAttacker",
}


# RD-18 §6.2 (IMP-039A 사용자 승인): 클래스 스킬 복합 효과 패밀리 F6~F9. 대상 하나가 패밀리를 정한다.
COMPOSITE_CLASS_FAMILIES = {
    "LockedEnemyMonsters": "F6",
    "SelectedDiscardCard": "F7",
    "AllySlots": "F8",
    "OtherLivingAllies": "F9",
    # RD-18 §6.4 (IMP-039B 사용자 A안 승인): ELE 클래스 스킬 F10~F13
    "FusionRecipeSelection": "F10",
    "PreSelectedSequence": "F11",
    "SelectedDiscardFusionMaterial": "F12",
    "DrawPileTop": "F13",
    # RD-18 §6.5 (IMP-040B 사용자 A안 승인): 몬스터 특성 전용 F14 소환 순차 효과, F15 융합 결과 강화 묶음
    "MonsterSummonSequence": "F14",
    "FusionResultBundle": "F15",
    # RD-18 §6.6 (IMP-039C 사용자 A안 승인): BEA 클래스 스킬 F16(진화 진행·진화 후 강화·진화 조건 피해), F17(라운드 진화 반응 드로우)
    "SelectedActiveIncompleteAlly": "F16",
    "SelectedEvolvedAlly": "F16",
    "SelectedEnemy": "F16",
    "RoundAllyEvolution": "F17",
    # RD-18 §6.7 (IMP-040C 사용자 A안 승인 D-5): 몬스터 특성 전용 F18 진화 아군 강화 묶음
    "EvolvedAllyBundle": "F18",
    # RD-18 §6.8 (IMP-039D 사용자 A안 승인 D-2·D-3): HOL 스킬 전용 F19 다중 대상 회복, F20 부활
    "SelectedHealableAllies": "F19",
    "SelectedReviveCandidate": "F20",
    # RD-18 §6.9 (IMP-040D 사용자 A안 승인 D-1): 몬스터 특성 전용 F21 부활 아군 지원 묶음 (EFF.MON.HOL.TP01.B 전용)
    "RevivedAllyBundle": "F21",
    # RD-18 §6.10 (IMP-039E 사용자 A안 승인 D-2): 공용 스킬 전용 F22 버린 더미 공용 비몬스터 스킬 회수 (EFF.COM.G23 전용)
    "SelectedDiscardCommonSkill": "F22",
    # 상세 설계 §6.3.6·§8.2 DR-03 (IMP-093): 함정 전용 F23 두 단계 묶음 (delayed 카드 전용)
    traps.TRAP_BRANCH_TARGET: traps.TRAP_FAMILY,
}
F7_EXHAUST_LIMIT_OMITTED_IDS = {"EFF.BEA.GK08"}
# RD-15 R3-D·RD-18 §6.2·§6.4·§6.6 (IMP-039C PM-FIX-01): 공식 BEA 복합 효과 ID별 승인 패밀리와 형태 서명.
# 서명은 F11이면 (1단계 op/to/2단계 op/to), 그 밖에는 분기 target이다. C# CompositeEffectSchema.OfficialBeaShapes와 같다.
OFFICIAL_BEA_SHAPES = {
    "EFF.BEA.GK08": ("F7", "SelectedDiscardCard"),
    "EFF.BEA.SK02": ("F11", "Shield/SelectedAlly/Draw/Player"),
    "EFF.BEA.SK08": ("F11", "MaxHpAdd/SelectedAlly/Shield/SelectedAlly"),
    "EFF.BEA.GK07": ("F11", "MaxHpAdd/SelectedEvolvableAlly/Shield/SelectedEvolvableAlly"),
    "EFF.BEA.GK01": ("F16", "SelectedActiveIncompleteAlly"),
    "EFF.BEA.GK03": ("F16", "SelectedEvolvedAlly"),
    "EFF.BEA.GK06": ("F16", "SelectedEnemy"),
    "EFF.BEA.GK04": ("F17", "RoundAllyEvolution"),
}
EXHAUST_REQUIRED_EFFECT_IDS = {
    "EFF.BEA.GK01", "EFF.BEA.GK08",
    "EFF.HOL.SK04", "EFF.HOL.SK05", "EFF.HOL.RK01", "EFF.HOL.RK02", "EFF.HOL.RK03", "EFF.HOL.RK04",
    # RD-15 R4-B·R4-C (IMP-039E FIX-04): 예비 자원·예비 패 회수·허무·타락한 의지·망각
    "EFF.COM.G08", "EFF.COM.G23", "EFF.CUR_001", "EFF.CUR_003", "EFF.CUR_005",
}
ALL_EFFECT_REFERENCE_TABLES = (
    "CardDef", "AllyMonsterDef", "RelicDef", "NodeBuffDef", "FloorEffectDef", "EnemyDef", "BossPatternDef",
)
MONSTER_COMPOSITE_FAMILIES = ("F14", "F15", "F18", "F21")
MONSTER_FAMILY_ROOT_FIELDS = {"F14": {"triggerEvent", "targetScope"},
                              "F15": {"triggerEvent", "targetScope", "entityCombatLimit", "successRule"},
                              "F18": {"triggerEvent", "targetScope", "entityCombatLimit", "successRule", "limitShareKey"},
                              "F21": {"triggerEvent", "targetScope", "originalCardCombatLimit", "successRule"}}
# RD-18 §6.5·§6.7·§6.9 FIX-02·FIX-04: 공식 몬스터 복합 특성 ID별 승인 패밀리 (C# CompositeEffectSchema.OfficialMonsterFamilies와 같다)
OFFICIAL_MONSTER_FAMILIES = {"EFF.MON.ELE.FS07": "F14", "EFF.MON.ELE.TP03.B": "F15",
                             "EFF.MON.BEA.TP01": "F18", "EFF.MON.BEA.EV05": "F18",
                             "EFF.MON.HOL.TP01.B": "F21"}
# RD-18 §6.5·§6.7·§6.9: 분기 1개, when {}, 단계 수·순서·대상·필드 고정 (C# CompositeEffectSchema.MonsterFamilyShapes와 같다)
MONSTER_FAMILY_SHAPES = {
    "F14": {"trigger": "OnSummon", "scope": "EnemyOne", "success": None, "limit": None, "to": "SelectedEnemy",
            "branch_fields": {"target", "when", "steps"}, "ops": ["Damage", "ApplyStatus"],
            "step_fields": [{"op", "to", "amount", "mode"}, {"op", "to", "statusId", "amount", "after"}]},
    "F15": {"trigger": "FusionResultPlaced", "scope": "PlacedFusionResult", "success": "BundleTargetBuffed",
            "limit": "OncePerEntity", "to": "PlacedFusionResult",
            "branch_fields": {"target", "when", "limit", "steps"}, "ops": ["MaxHpAdd", "AllyAtkAdd", "Shield"],
            "step_fields": [{"op", "to", "amount", "duration"}, {"op", "to", "amount", "duration"}, {"op", "to", "amount"}]},
    # RD-18 §6.7 D-5: F15 구조를 재사용하되 Fusion 전용 발동·대상과 분기 OncePerEntity를 상속하지 않는다.
    "F18": {"trigger": "OtherAllyEvolved", "scope": "EvolvedAlly", "success": "BundleTargetBuffed", "limit": None,
            "to": "EvolvedAlly", "branch_fields": {"target", "when", "steps"}, "ops": ["AllyAtkAdd", "Shield"],
            "step_fields": [{"op", "to", "amount", "duration"}, {"op", "to", "amount"}]},
    # RD-18 §6.9 D-1·FIX-02·03 (IMP-040D): EFF.MON.HOL.TP01.B 발키리 부활 지원 묶음 전용
    "F21": {"trigger": "OtherAllyRevived", "scope": "RevivedAlly", "success": "BundleTargetBuffed", "limit": "OncePerEntity",
            "to": "RevivedAlly", "branch_fields": {"target", "when", "limit", "steps"}, "ops": ["AllyAtkAdd", "Shield"],
            "step_fields": [{"op", "to", "amount", "duration"}, {"op", "to", "amount"}]},
}
# RD-15 공식 수치: 단계별 amount, 전투 한도(F15·F18 entityCombatLimit / F21 originalCardCombatLimit), F14 상태
OFFICIAL_MONSTER_COMPOSITES = {
    "EFF.MON.ELE.FS07": ([6, 3], None, "STATUS_BURN"),
    "EFF.MON.ELE.TP03.B": ([3, 2, 5], 2, None),
    # RD-15 R3-D (IMP-040C D-5): 숲의 군주 ATK +2·Shield 3, 고대 늑대신 ATK +2·Shield 5, 합산 개체당 3회
    "EFF.MON.BEA.TP01": ([2, 3], 3, None),
    "EFF.MON.BEA.EV05": ([2, 5], 3, None),
    # RD-15 R3-E (IMP-040D D-1): 발키리 ATK +2·Shield 3, 원본 카드당 3회
    "EFF.MON.HOL.TP01.B": ([2, 3], 3, None),
}
COMPOSITE_FAMILY_OPS = {"F6": ["ApplyStatus"], "F7": ["MoveToHand"], "F8": ["CreateToken"], "F9": ["AllyAtkAdd"]}
COMPOSITE_LOCKED_COUNTS = ("One", "TwoOrMore")
COMPOSITE_TOKEN_SLOTS = ("FirstEmpty", "SacrificeReserved")
COMPOSITE_LIMIT_FIELDS = {"limitScope", "limitCount", "successRule"}
COMPOSITE_F7_LIMIT = ("Round", 1, "CardMovedToHand")

# RD-18 §6.2·§6.4·§6.6·§6.8 FIX-06: 스킬 카드의 effectId 단독으로만 참조하는 복합 효과 패밀리.
ELE_SINGLE_STEP_FAMILIES = ("F10", "F12", "F13")
SKILL_ONLY_COMPOSITE_FAMILIES = ("F7", "F10", "F11", "F12", "F13", "F16", "F17", "F19", "F20", "F22", traps.TRAP_FAMILY)
# FIX-02: 공식 융합 스킬의 레시피 목록 (RD-15 R3-C 기믹 스킬, RD-18 부록 §6). 추가·누락·대체·순서 변경을 거부한다.
OFFICIAL_FUSION_RECIPES = {
    "EFF.ELE.GK01": ["FUS.ELE.01", "FUS.ELE.03", "FUS.ELE.04"],
    "EFF.ELE.GK02": ["FUS.ELE.02", "FUS.ELE.05", "FUS.ELE.06"],
    "EFF.ELE.GK03": ["FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.07"],
    "EFF.ELE.GK04": ["FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.03", "FUS.ELE.04", "FUS.ELE.05", "FUS.ELE.06", "FUS.ELE.07"],
}
# F11 승인 형태 13종 (ELE 6 + IMP-039C BEA 3 + IMP-039D HOL 4, SK02는 ELE GK08과 동일 키의 when={} 변형):
# (1단계 op, to, 2단계 op, to) -> (허용 when 목록, 분기 한도, 단계별 필드 집합, after, duration)
SEQUENCE_SHAPES = {
    ("RemoveStatus", "SelectedEnemy", "Shield", "SelectedAlly"):
        ([{}], None, ({"op", "to", "statusId", "maxAmount"}, {"op", "to", "amountPerRemoved"}), None, None),
    ("AllyAtkAdd", "SelectedAlly", "ApplyStatus", "SelectedAlly"):
        ([{}], "ActiveSameDefinition", ({"op", "to", "amount", "duration"}, {"op", "to", "statusId", "amount"}), None, "NextRoundEnd"),
    ("Damage", "SelectedEnemy", "Damage", "RemainingEnemyMonsters"):
        ([{}], None, ({"op", "to", "amount", "mode"}, {"op", "to", "amount", "mode", "after"}), "Killed", None),
    ("RemoveStatus", "SelectedAlly", "Shield", "SelectedAlly"):
        ([{"precondition": "SelectedAllyHasStatus"}], None, ({"op", "to", "statusId", "all"}, {"op", "to", "amount"}), None, None),
    ("Draw", "Player", "Shield", "SelectedAlly"):
        ([{}], None, ({"op", "to", "amount"}, {"op", "to", "amount"}), None, None),
    ("Damage", "SelectedEnemy", "ApplyStatus", "SelectedEnemy"):
        ([{"precondition": "LivingAllyFusionResult"}, {}], None,
         ({"op", "to", "amount", "mode"}, {"op", "to", "statusId", "amount", "after"}), "Survived", None),
    # RD-18 §6.4 (IMP-039C C2·FIX-02): BEA 순차 스킬 3종
    ("Shield", "SelectedAlly", "Draw", "Player"):
        ([{}], None, ({"op", "to", "amount"}, {"op", "to", "amount"}), None, None),
    ("MaxHpAdd", "SelectedAlly", "Shield", "SelectedAlly"):
        ([{}], "OncePerEntity", ({"op", "to", "amount", "duration"}, {"op", "to", "amount"}), None, "EntityOrBattleEnd"),
    ("MaxHpAdd", "SelectedEvolvableAlly", "Shield", "SelectedEvolvableAlly"):
        ([{}], "OncePerEntity", ({"op", "to", "amount", "duration"}, {"op", "to", "amount"}), None, "EntityOrBattleEnd"),
    # RD-18 §6.8 (IMP-039D D-1·FIX-02): HOL 순차 스킬 신규 3키 (SK02는 위 Damage→ApplyStatus의 when={} 변형)
    ("ApplyStatus", "SelectedEnemy", "Shield", "SelectedAlly"):
        ([{}], None, ({"op", "to", "statusId", "amount"}, {"op", "to", "amount"}), None, None),
    ("Heal", "SelectedHealableAlly", "Shield", "SelectedHealableAlly"):
        ([{}], None, ({"op", "to", "amount"}, {"op", "to", "amount", "after"}), "Healed", None),
    ("Heal", "SelectedHealableAlly", "Draw", "Player"):
        ([{}], None, ({"op", "to", "amount"}, {"op", "to", "amount", "after"}), "Healed", None),
    # RD-18 §6.10 (IMP-039E D-2·FIX-08): G22 보급 선별 전용 형태 (SEQUENCE_SHAPE_OWNERS)
    ("Discard", "SelectedHandCard", "Draw", "Player"):
        ([{}], None, ({"op", "to", "cardFilter"}, {"op", "to", "amount"}), None, None),
}
# RD-18 §6.10 FIX-08: 공식 ID 전용 F11 형태. 다른 효과는 이 형태를 쓸 수 없다.
SEQUENCE_SHAPE_OWNERS = {("Discard", "SelectedHandCard", "Draw", "Player"): "EFF.COM.G22"}
COMMON_SKILL_CARD_FILTER = "CommonNonMonsterSkillCard"
# RD-18 §6.10 D-1: F1 무조건 분기(when {})의 공식 ID별 단계 (연산, 수명). 그 밖의 효과는 기존 AllyAtkAdd·RoundEnd만 허용한다.
F1_UNCONDITIONAL_OVERRIDES = {"EFF.COM.G05": ("AllyAtkAdd", "NextRoundEnd"), "EFF.COM.G19": ("DefAdd", "RoundEnd")}
F1_UNCONDITIONAL_DEFAULT = ("AllyAtkAdd", "RoundEnd")
F22_EFFECT_ID = "EFF.COM.G23"
OFFICIAL_SEQUENCE_WHEN_EXACT = {
    "EFF.ELE.GK08": {"precondition": "LivingAllyFusionResult"},
}
F20_CANDIDATE_FILTERS = ("EligibleOriginal", "OriginalCostAtMost", "HasOwnOnReviveTrait")

# RD-15 R3-E · RD-18 §6.8 (IMP-039D): 공식 HOL 카드 34종 (displayName, kind, cost, ref, exhaust)
OFFICIAL_HOL_CARDS = {
    "RD15_C_HOL_NM01": ("이단 심판관", "Monster", 1, "RD15_M_HOL_NM01", False),
    "RD15_C_HOL_NM02": ("철퇴병", "Monster", 1, "RD15_M_HOL_NM02", False),
    "RD15_C_HOL_NM03": ("고위 심판관", "Monster", 2, "RD15_M_HOL_NM03", False),
    "RD15_C_HOL_NM04": ("빛의 창병", "Monster", 2, "RD15_M_HOL_NM04", False),
    "RD15_C_HOL_NM05": ("방패병", "Monster", 2, "RD15_M_HOL_NM05", False),
    "RD15_C_HOL_NM06": ("신성한 수도사", "Monster", 1, "RD15_M_HOL_NM06", False),
    "RD15_C_HOL_NM07": ("견습 사제", "Monster", 1, "RD15_M_HOL_NM07", False),
    "RD15_C_HOL_NM08": ("분향의 시종", "Monster", 1, "RD15_M_HOL_NM08", False),
    "RD15_C_HOL_NM09": ("구원자", "Monster", 2, "RD15_M_HOL_NM09", False),
    "RD15_C_HOL_NM10": ("성소 수호자", "Monster", 2, "RD15_M_HOL_NM10", False),
    "RD15_C_HOL_NM11": ("축복받은 성기사", "Monster", 2, "RD15_M_HOL_NM11", False),
    "RD15_C_HOL_NM12": ("성소 종지기", "Monster", 1, "RD15_M_HOL_NM12", False),
    "RD15_C_HOL_NM13": ("전장의 부제", "Monster", 2, "RD15_M_HOL_NM13", False),
    "RD15_C_HOL_NM14": ("순례의 수문장", "Monster", 2, "RD15_M_HOL_NM14", False),
    "RD15_C_HOL_NM15": ("서임 기사", "Monster", 2, "RD15_M_HOL_NM15", False),
    "RD15_C_HOL_TP01": ("발키리", "Monster", 3, "RD15_M_HOL_TP01", False),
    "RD15_C_HOL_TP02": ("대천사", "Monster", 3, "RD15_M_HOL_TP02", False),
    "RD15_C_HOL_TP03": ("성역 기사", "Monster", 3, "RD15_M_HOL_TP03", False),
    "RD15_C_HOL_SK01": ("빛의 장막", "Skill", 1, "EFF.HOL.SK01", False),
    "RD15_C_HOL_SK02": ("징벌의 십자가", "Skill", 2, "EFF.HOL.SK02", False),
    "RD15_C_HOL_SK03": ("심판의 일격", "Skill", 2, "EFF.HOL.SK03", False),
    "RD15_C_HOL_SK04": ("최후의 심판", "Skill", 3, "EFF.HOL.SK04", True),
    "RD15_C_HOL_SK05": ("신의 가호", "Skill", 3, "EFF.HOL.SK05", True),
    "RD15_C_HOL_SK06": ("성수 봉함", "Skill", 1, "EFF.HOL.SK06", False),
    "RD15_C_HOL_SK07": ("금빛 사슬", "Skill", 2, "EFF.HOL.SK07", False),
    "RD15_C_HOL_SK08": ("묵도의 장막", "Skill", 2, "EFF.HOL.SK08", False),
    "RD15_C_HOL_HK01": ("응급 축도", "Skill", 1, "EFF.HOL.HK01", False),
    "RD15_C_HOL_HK02": ("봉합의 성언", "Skill", 2, "EFF.HOL.HK02", False),
    "RD15_C_HOL_HK03": ("나누는 은총", "Skill", 2, "EFF.HOL.HK03", False),
    "RD15_C_HOL_HK04": ("상흔의 준비", "Skill", 2, "EFF.HOL.HK04", False),
    "RD15_C_HOL_RK01": ("부활의 기도", "Skill", 2, "EFF.HOL.RK01", True),
    "RD15_C_HOL_RK02": ("새벽의 호명", "Skill", 1, "EFF.HOL.RK02", True),
    "RD15_C_HOL_RK03": ("구국의 종소리", "Skill", 3, "EFF.HOL.RK03", True),
    "RD15_C_HOL_RK04": ("잃은 이름의 성가", "Skill", 2, "EFF.HOL.RK04", True),
}

# RD-15 R3-E · RD-18 §6.8 (IMP-039D): 공식 HOL 단일 효과 6종 (kind, amount, targetScope, sourceFilter)
OFFICIAL_HOL_SINGLE_EFFECTS = {
    "EFF.HOL.SK01": ("Shield", 2, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
    "EFF.HOL.SK03": ("Damage", 7, "EnemyOne", "SkillDamageFormula"),
    "EFF.HOL.SK04": ("Damage", 5, "AllEnemyMonsters", "SkillDamageFormula"),
    "EFF.HOL.SK05": ("Shield", 5, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
    "EFF.HOL.SK08": ("Shield", 7, "AllyOne", "ShieldAbsorbAndExpire"),
    "EFF.HOL.HK02": ("Heal", 8, "SelectedHealableAlly", None),
}

# RD-15 R3-E · RD-18 §6.8 (IMP-039D): 공식 HOL 복합 효과 10종 (정확한 branches 구조)
OFFICIAL_HOL_COMPOSITE_EFFECTS = {
    "EFF.HOL.SK02": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Damage", "to": "SelectedEnemy", "amount": 5, "mode": "SkillDamageFormula"},
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_WEAK", "amount": 1, "after": "Survived"}]}],
    "EFF.HOL.SK06": [{"target": "PreSelectedSequence", "when": {"precondition": "SelectedAllyHasStatus"}, "steps": [
        {"op": "RemoveStatus", "to": "SelectedAlly", "statusId": "STATUS_POISON", "all": True},
        {"op": "Shield", "to": "SelectedAlly", "amount": 2}]}],
    "EFF.HOL.SK07": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BIND", "amount": 1},
        {"op": "Shield", "to": "SelectedAlly", "amount": 3}]}],
    "EFF.HOL.HK01": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Heal", "to": "SelectedHealableAlly", "amount": 3},
        {"op": "Shield", "to": "SelectedHealableAlly", "amount": 2, "after": "Healed"}]}],
    "EFF.HOL.HK03": [{"target": "SelectedHealableAllies", "when": {}, "minTargets": 1, "maxTargets": 2,
                      "steps": [{"op": "Heal", "amount": 4}]}],
    "EFF.HOL.HK04": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Heal", "to": "SelectedHealableAlly", "amount": 5},
        {"op": "Draw", "to": "Player", "amount": 1, "after": "Healed"}]}],
    "EFF.HOL.RK01": [{"target": "SelectedReviveCandidate", "when": {}, "steps": [
        {"op": "Revive", "candidateFilter": "EligibleOriginal"}]}],
    "EFF.HOL.RK02": [{"target": "SelectedReviveCandidate", "when": {}, "steps": [
        {"op": "Revive", "candidateFilter": "OriginalCostAtMost", "maxCost": 1}]}],
    "EFF.HOL.RK03": [{"target": "SelectedReviveCandidate", "when": {}, "steps": [
        {"op": "Revive", "candidateFilter": "EligibleOriginal", "onRevived": [{"op": "Shield", "amount": 6}]}]}],
    "EFF.HOL.RK04": [{"target": "SelectedReviveCandidate", "when": {}, "steps": [
        {"op": "Revive", "candidateFilter": "HasOwnOnReviveTrait", "onRevived": [{"op": "Shield", "amount": 3}]}]}],
}
OFFICIAL_SEQUENCE_AMOUNTS = {
    "EFF.BEA.SK02": (2, 1),
    "EFF.BEA.SK08": (2, 3),
    "EFF.BEA.GK07": (3, 3),
}
OFFICIAL_BEA_SINGLE_AMOUNTS = {
    "EFF.BEA.GK01": 1,
    "EFF.BEA.GK03": 3,
    "EFF.BEA.GK04": 2,
    "EFF.BEA.GK06": 8,
}


# RD-15 R4-A·R4-B·R4-C · RD-21 PACKAGE-03 · RD-18 §6.10 (IMP-039E FIX-04): 공식 공용·저주 카드 28종
# (displayName, kind, classId, cost, monsterId|effectId, exhaust, ethereal)
OFFICIAL_COMMON_CARDS = {
    "RD15_C_G10": ("예비 교대병", "Monster", "COM", 1, "RD15_M_G10", False, False),
    "RD15_C_G11": ("쇠뇌 지원병", "Monster", "COM", 2, "RD15_M_G11", False, False),
    "RD15_C_G09": ("전선 방벽병", "Monster", "COM", 2, "RD15_M_G09", False, False),
    "RD15_C_G25": ("중열 보병", "Monster", "COM", 2, "RD15_M_G25", False, False),
    "RD15_C_G26": ("전열 호위병", "Monster", "COM", 2, "RD15_M_G26", False, False),
    "RD15_C_G12": ("포대 운반병", "Monster", "COM", 3, "RD15_M_G12", False, False),
    "RD15_C_G01": ("중갑 수비병", "Monster", "COM", 3, "RD15_M_G01", False, False),
    "RD15_C_G02": ("정밀 사격", "Skill", "COM", 2, "EFF.COM.G02", False, False),
    "RD15_C_G03": ("파편탄", "Skill", "COM", 2, "EFF.COM.G03", False, False),
    "RD15_C_G04": ("방진", "Skill", "COM", 2, "EFF.COM.G04", False, False),
    "RD15_C_G05": ("전열 정비", "Skill", "COM", 2, "EFF.COM.G05", False, False),
    "RD15_C_G06": ("응급 해독", "Skill", "COM", 1, "EFF.COM.G06", False, False),
    "RD15_C_G07": ("재배치", "Skill", "COM", 2, "EFF.COM.G07", False, False),
    "RD15_C_G08": ("예비 자원", "Skill", "COM", 1, "EFF.COM.G08", True, False),
    "RD15_C_G13": ("불씨 조명", "Skill", "COM", 1, "EFF.COM.G13", False, False),
    "RD15_C_G14": ("화상 진정", "Skill", "COM", 1, "EFF.COM.G14", False, False),
    "RD15_C_G15": ("박자 끊기", "Skill", "COM", 2, "EFF.COM.G15", False, False),
    "RD15_C_G16": ("근력 저하", "Skill", "COM", 1, "EFF.COM.G16", False, False),
    "RD15_C_G17": ("급소 표시", "Skill", "COM", 1, "EFF.COM.G17", False, False),
    "RD15_C_G18": ("비상 엄호", "Skill", "COM", 2, "EFF.COM.G18", False, False),
    "RD15_C_G19": ("방어 태세", "Skill", "COM", 1, "EFF.COM.G19", False, False),
    "RD15_C_G22": ("보급 선별", "Skill", "COM", 1, "EFF.COM.G22", False, False),
    "RD15_C_G23": ("예비 패 회수", "Skill", "COM", 2, "EFF.COM.G23", True, False),
    "CUR_001": ("허무", "Curse", "CUR", 1, "EFF.CUR_001", True, False),
    "CUR_002": ("저주의 낙인", "Curse", "CUR", 0, "EFF.CUR_002", False, True),
    "CUR_003": ("타락한 의지", "Curse", "CUR", 2, "EFF.CUR_003", True, False),
    "CUR_004": ("피의 대가", "Curse", "CUR", 0, "EFF.CUR_004", False, True),
    "CUR_005": ("망각", "Curse", "CUR", 1, "EFF.CUR_005", True, False),
}
# RD-12·RD-15 R4-A·R4-B, DR-04 (IMP-093): POOL.COMMON 공식 27종 (공통 몬스터 7 + 공통 획득 스킬 16 + 공용 함정 4)
OFFICIAL_COMMON_POOL = ([cid for cid, spec in OFFICIAL_COMMON_CARDS.items() if spec[2] == "COM"]
                        + [cid for cid, spec in traps.OFFICIAL_TRAP_CARDS.items() if spec[1] == "COM"])


def _common_single(kind, scope, amount=None, trigger="CardPlayConfirmed", **extra):
    row = {"kind": kind, "applicationMode": "Grant"}
    if amount is not None:
        row["amount"] = amount
    row.update({"triggerEvent": trigger, "targetScope": scope, **extra})
    return row


# 공식 단일 효과 15종 (id·displayName을 뺀 전체 필드). 저주 사용 불가 2종은 OnDraw, 사용 가능 3종은 CardPlayConfirmed (D-3).
OFFICIAL_COMMON_SINGLE_EFFECTS = {
    "EFF.COM.G02": _common_single("Damage", "EnemyOne", 5, sourceFilter="SkillDamageFormula"),
    "EFF.COM.G03": _common_single("Damage", "AllEnemyMonsters", 2, sourceFilter="SkillDamageFormula"),
    "EFF.COM.G04": _common_single("Shield", "AllyOne", 6, sourceFilter="ShieldAbsorbAndExpire"),
    "EFF.COM.G06": _common_single("RemoveStatus", "SelectedAllyWithStatus", sourceFilter="RemoveAllStacks", statusId="STATUS_POISON"),
    "EFF.COM.G07": _common_single("Draw", "PlayerHand", 2),
    "EFF.COM.G08": _common_single("CrystalGain", "NextPlayerTurnCrystal", 1),
    "EFF.COM.G14": _common_single("RemoveStatus", "SelectedAllyWithStatus", sourceFilter="RemoveAllStacks", statusId="STATUS_BURN"),
    "EFF.COM.G16": _common_single("ApplyStatus", "EnemyOne", 2, statusId="STATUS_WEAK"),
    "EFF.COM.G17": _common_single("ApplyStatus", "EnemyOne", 1, statusId="STATUS_VULNERABLE"),
    "EFF.COM.G18": _common_single("Shield", "AllLivingAllyMonsters", 3, sourceFilter="ShieldAbsorbAndExpire"),
    "EFF.CUR_001": _common_single("Damage", "Player", 1, sourceFilter="CurseDamageShieldable"),
    "EFF.CUR_002": _common_single("ApplyStatus", "Player", 2, trigger="OnDraw", sourceFilter="ActualHandDrawOnly", statusId="STATUS_BURN"),
    "EFF.CUR_003": _common_single("ApplyStatus", "AllyOne", 2, statusId="STATUS_WEAK"),
    "EFF.CUR_004": _common_single("Damage", "Player", 3, trigger="OnDraw", sourceFilter="CurseDamageShieldable"),
    "EFF.CUR_005": _common_single("Exhaust", "RandomOtherEligibleHandCardByIdAsc", 1, sourceFilter="EligibleHandExhaustRequireAtLeastOne"),
}
# 공식 복합 효과 6종 (정확한 branches 구조): F1 G05·G19, F11 G13·G15·G22, F22 G23
OFFICIAL_COMMON_COMPOSITE_EFFECTS = {
    "EFF.COM.G05": [{"target": "SelectedLivingAlly", "when": {}, "steps": [{"op": "AllyAtkAdd", "amount": 2, "duration": "NextRoundEnd"}],
                     "limit": "ActiveSameDefinition"}],
    "EFF.COM.G19": [{"target": "SelectedLivingAlly", "when": {}, "steps": [{"op": "DefAdd", "amount": 2, "duration": "RoundEnd"}],
                     "limit": "ActiveSameDefinition"}],
    "EFF.COM.G13": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Damage", "to": "SelectedEnemy", "amount": 2, "mode": "SkillDamageFormula"},
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BURN", "amount": 1, "after": "Survived"}]}],
    "EFF.COM.G15": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "ApplyStatus", "to": "SelectedEnemy", "statusId": "STATUS_BIND", "amount": 1},
        {"op": "Shield", "to": "SelectedAlly", "amount": 2}]}],
    "EFF.COM.G22": [{"target": "PreSelectedSequence", "when": {}, "steps": [
        {"op": "Discard", "to": "SelectedHandCard", "cardFilter": "CommonNonMonsterSkillCard"},
        {"op": "Draw", "to": "Player", "amount": 2}]}],
    "EFF.COM.G23": [{"target": "SelectedDiscardCommonSkill", "when": {},
                     "steps": [{"op": "MoveToHand", "cardFilter": "CommonNonMonsterSkillCard"}]}],
}
COMMON_EFFECT_CARD_CLASSES = (("EFF.COM.", "COM"), ("EFF.CUR_", "CUR"))
CARD_KINDS = ("Monster", "Skill", "Curse")


def common_effect_card_class(effect_id) -> str | None:
    """RD-18 §6.10 FIX-05: EFF.COM.*은 COM 카드, EFF.CUR_*은 CUR 카드만 참조한다."""
    if isinstance(effect_id, str):
        for prefix, class_id in COMMON_EFFECT_CARD_CLASSES:
            if effect_id.startswith(prefix):
                return class_id
    return None


def common_card_contract_errors(rec_id: str, row: dict):
    """RD-18 §6.10 (IMP-039E FIX-02·04·D-3): 공식 공용·저주 카드 28종 고정 검증."""
    if not (rec_id.startswith("RD15_C_G") or rec_id.startswith("CUR_")):
        return
    spec = OFFICIAL_COMMON_CARDS.get(rec_id)
    if spec is None:
        yield "id", "공식 공용·저주 카드 28종에 등록되지 않은 ID입니다 (RD-18 §6.10)."
        return
    name, kind, class_id, cost, ref, exhaust, ethereal = spec
    label = f"공식 공용·저주 카드 '{rec_id}'"
    for field, expected in (("displayName", name), ("kind", kind), ("classId", class_id)):
        if row.get(field) != expected:
            yield field, f"{label}의 {field}는 '{expected}'여야 합니다 (RD-15 R4-A·R4-B·R4-C)."
    if type(row.get("cost")) is not int or row.get("cost") != cost:
        yield "cost", f"{label}의 cost는 {cost}여야 합니다 (RD-15 R4-A·R4-B·R4-C, D-3)."
    ref_field = "monsterId" if kind == "Monster" else "effectId"
    if row.get(ref_field) != ref:
        yield ref_field, f"{label}의 {ref_field}는 '{ref}'여야 합니다."
    allowed = {"id", "displayName", "kind", "classId", "cost", ref_field}
    if exhaust:
        allowed.add("exhaust")
        if row.get("exhaust") is not True:
            yield "exhaust", f"{label}는 exhaust: true가 필수입니다 (RD-15 R4-B·R4-C, FIX-04)."
    elif "exhaust" in row:
        yield "exhaust", f"{label}는 Exhaust가 금지된 카드입니다 (RD-15 R4-B·R4-C, FIX-04)."
    if ethereal:
        allowed.add("ethereal")
        if row.get("ethereal") is not True:
            yield "ethereal", f"{label}는 사용 불가 저주로 ethereal: true가 필수입니다 (RD-15 R4-C, D-3)."
    elif "ethereal" in row:
        yield "ethereal", f"{label}는 Ethereal이 금지된 카드입니다 (RD-15 R4-C, D-3)."
    for extra in sorted(row.keys() - allowed - {"exhaust", "ethereal"}):
        yield extra, f"{label}에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.10)."


def common_effect_contract_errors(rec_id: str, row: dict):
    """RD-18 §6.10 (IMP-039E FIX-04·08·D-1~3): 공식 공용·저주 효과 21종 고정 검증 (단일·복합)."""
    if not common_effect_card_class(rec_id) or traps.is_trap_effect_id(rec_id):
        return  # 공용 함정 효과는 traps.trap_effect_errors가 맡는다 (DR-03)
    label = f"공식 공용·저주 효과 '{rec_id}'"
    if rec_id in OFFICIAL_COMMON_SINGLE_EFFECTS:
        spec = OFFICIAL_COMMON_SINGLE_EFFECTS[rec_id]
        if row.get("kind") != spec["kind"]:
            yield "kind", f"{label}의 kind는 '{spec['kind']}'여야 합니다 (RD-18 §6.10)."
            return
        for field, expected in spec.items():
            if field != "kind" and (row.get(field) != expected or type(row.get(field)) is not type(expected)):
                yield field, f"{label}의 {field}는 {expected!r}여야 합니다 (RD-15 R4-B·R4-C, RD-18 §6.10)."
        for extra in sorted(row.keys() - set(spec) - {"id", "displayName"}):
            yield extra, f"{label}에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.10)."
        return
    if rec_id in OFFICIAL_COMMON_COMPOSITE_EFFECTS:
        if row.get("kind") != "Composite":
            yield "kind", f"{label}는 Composite여야 합니다 (RD-18 §6.10)."
            return
        expected = OFFICIAL_COMMON_COMPOSITE_EFFECTS[rec_id]
        if json.dumps(row.get("branches"), sort_keys=True, ensure_ascii=False) != json.dumps(expected, sort_keys=True, ensure_ascii=False):
            yield "branches", f"{label}의 branches가 승인된 공식 계약과 일치하지 않습니다 (RD-15 R4-B, RD-21 PACKAGE-03, RD-18 §6.10)."
        return
    yield "id", "공식 공용·저주 효과 21종에 등록되지 않은 ID입니다 (RD-18 §6.10)."


def positive_int(value) -> bool:
    return type(value) is int and 1 <= value <= 2147483647


def bea_shape_signature(family, branches) -> str | None:
    branch = branches[0]
    if not isinstance(branch, dict):
        return None
    if family != "F11":
        return branch.get("target") if isinstance(branch.get("target"), str) else None
    steps = branch.get("steps")
    if not isinstance(steps, list) or len(steps) != 2:
        return None
    return "/".join(f"{s.get('op')}/{s.get('to')}" if isinstance(s, dict) else "?" for s in steps)


def composite_family(branches) -> str | None:
    targets = {b.get("target") if isinstance(b.get("target"), str) else None for b in branches if isinstance(b, dict)}
    if len(targets) == 1 and all(isinstance(b, dict) for b in branches):
        return COMPOSITE_CLASS_FAMILIES.get(next(iter(targets)))
    return None


def validate_monster_family(family, row, branches):
    """RD-18 §6.5 F14·F15, §6.7 F18, §6.9 F21 검증. C# ValidateMonsterFamily와 같은 판정."""
    shape = MONSTER_FAMILY_SHAPES[family]
    amounts, entity_limit, official_status = OFFICIAL_MONSTER_COMPOSITES.get(row.get("id"), (None, None, None))
    if family == "F21" and row.get("id") != "EFF.MON.HOL.TP01.B":
        yield "branches", "F21(RevivedAllyBundle)은 공식 효과 'EFF.MON.HOL.TP01.B' 전용입니다 (RD-18 §6.9 FIX-02)."
    if row.get("triggerEvent") != shape["trigger"]:
        yield "triggerEvent", f"{family}는 triggerEvent {shape['trigger']}가 필요합니다."
    if row.get("targetScope") != shape["scope"]:
        yield "targetScope", f"{family}는 targetScope {shape['scope']}가 필요합니다."
    if family in ("F15", "F18"):
        limit = row.get("entityCombatLimit")
        if type(limit) is not int or limit < 1:
            yield "entityCombatLimit", "1 이상 정수 entityCombatLimit가 필요합니다."
        elif entity_limit is not None and limit != entity_limit:
            yield "entityCombatLimit", f"공식 수치 {entity_limit}와 다릅니다 (RD-15 R3-C)."
        if row.get("successRule") != shape["success"]:
            yield "successRule", f"successRule {shape['success']}가 필요합니다."
    elif family == "F21":
        limit = row.get("originalCardCombatLimit")
        if type(limit) is not int or limit < 1:
            yield "originalCardCombatLimit", "1 이상 정수 originalCardCombatLimit가 필요합니다 (RD-18 §6.9 D-1)."
        elif entity_limit is not None and limit != entity_limit:
            yield "originalCardCombatLimit", f"공식 수치 {entity_limit}와 다릅니다 (RD-15 R3-E)."
        if row.get("successRule") != shape["success"]:
            yield "successRule", f"successRule {shape['success']}가 필요합니다."
    if len(branches) != 1:
        yield "branches", "분기 1개가 필요합니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - shape["branch_fields"]:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
        if not isinstance(branch.get("when"), dict) or branch["when"]:
            yield path + ".when", "분기 조건은 빈 객체여야 합니다."
        if shape["limit"] is not None and branch.get("limit") != shape["limit"]:
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        steps = branch.get("steps")
        if (not isinstance(steps, list) or len(steps) != len(shape["ops"]) or not all(isinstance(x, dict) for x in steps)
                or [x.get("op") for x in steps] != shape["ops"]):
            yield path + ".steps", f"단계 {' → '.join(shape['ops'])}가 순서대로 필요합니다."
            continue
        for j, step in enumerate(steps):
            step_path = f"{path}.steps[{j}]"
            if step.get("to") != shape["to"]:
                yield step_path + ".to", f"대상은 {shape['to']}여야 합니다."
            if not positive_int(step.get("amount")):
                yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
            elif amounts is not None and step["amount"] != amounts[j]:
                yield step_path + ".amount", f"공식 수치 {amounts[j]}와 다릅니다 (RD-15 R3-C)."
            if "mode" in step and step["mode"] != "SkillDamageFormula":
                yield step_path + ".mode", "SkillDamageFormula가 필요합니다."
            if "after" in step and step["after"] != "Survived":
                yield step_path + ".after", "선행 피해 결과 조건은 Survived여야 합니다."
            if "duration" in step and step["duration"] != "EntityOrBattleEnd":
                yield step_path + ".duration", "능력치 강화 수명이 잘못되었습니다."
            if "statusId" in step:
                if not isinstance(step["statusId"], str) or not step["statusId"].strip():
                    yield step_path + ".statusId", "참조 ID가 필요합니다."
                elif official_status is not None and step["statusId"] != official_status:
                    yield step_path + ".statusId", f"공식 상태 {official_status}와 다릅니다 (RD-15 R3-C)."
            if step.keys() != shape["step_fields"][j]:
                yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def is_monster_only_composite(row: dict) -> bool:
    """RD-18 §6.5 F14·F15: 같은 클래스 몬스터 도메인의 AllyMonsterDef만 참조하는 몬스터 특성 전용 복합 효과인지 (FIX-05)."""
    branches = row.get("branches")
    return (row.get("kind") == "Composite" and isinstance(branches, list) and bool(branches)
            and composite_family(branches) in MONSTER_COMPOSITE_FAMILIES)


def is_monster_only_effect(row: dict) -> bool:
    """F14·F15·F18·ExtraAttack·originalCardCombatLimit·limitShareKey: 몬스터 특성 전용 효과 (FIX-05).
    C# MonsterTraitSchema.IsMonsterOnlyEffect와 같다."""
    return (row.get("kind") == "ExtraAttack" or "originalCardCombatLimit" in row or "limitShareKey" in row
            or is_monster_only_composite(row))


def validate_class_family_step(family, step, step_path):
    op = step.get("op")
    if op == "ApplyStatus" and family == "F6":
        expected = {"op", "statusId", "amount"}
        if not isinstance(step.get("statusId"), str) or not step["statusId"].strip():
            yield step_path + ".statusId", "참조 ID가 필요합니다."
    elif op == "MoveToHand" and family == "F7":
        expected = {"op", "cardFilter"}
        if step.get("cardFilter") != "OriginalMonsterCard":
            yield step_path + ".cardFilter", "OriginalMonsterCard만 허용됩니다."
    elif op == "CreateToken" and family == "F8":
        expected = {"op", "amount", "slot", "onCreated"} | ({"tokenChoices"} if "tokenChoices" in step else {"tokenId"})
        if "tokenId" in step and "tokenChoices" in step:
            expected = set()
        if "tokenId" in step and (not isinstance(step.get("tokenId"), str) or not step["tokenId"].strip()):
            yield step_path + ".tokenId", "참조 ID가 필요합니다."
        if "tokenChoices" in step:
            choices = step.get("tokenChoices")
            if (not isinstance(choices, list) or len(choices) < 2
                    or any(not isinstance(c, str) or not c.strip() for c in choices) or len(set(choices)) != len(choices)):
                yield step_path + ".tokenChoices", "중복 없는 토큰 ID 2개 이상이 필요합니다."
        if step.get("slot") not in COMPOSITE_TOKEN_SLOTS:
            yield step_path + ".slot", "FirstEmpty 또는 SacrificeReserved가 필요합니다."
        follow = step.get("onCreated")
        if (not isinstance(follow, list) or len(follow) != 1 or not isinstance(follow[0], dict)
                or follow[0].keys() != {"op", "amount"} or follow[0].get("op") != "Shield"
                or not positive_int(follow[0].get("amount"))):
            yield step_path + ".onCreated", "생성된 개체에만 적용하는 Shield 단계 1개가 필요합니다."
    elif op == "AllyAtkAdd" and family == "F9":
        expected = {"op", "amount", "duration"}
        if step.get("duration") != "NextRoundEnd":
            yield step_path + ".duration", "능력치 강화 수명이 잘못되었습니다."
    else:
        yield step_path + ".op", "승인된 단계 연산이 필요합니다."
        return
    if "amount" in expected and not positive_int(step.get("amount")):
        yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
    if step.keys() != expected:
        yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_class_family(family, row, branches):
    if family == "F7" and row.get("id") not in F7_EXHAUST_LIMIT_OMITTED_IDS:
        scope, count, rule = COMPOSITE_F7_LIMIT
        if row.get("limitScope") != scope:
            yield "limitScope", "Round 한도가 필요합니다."
        if row.get("limitCount") != count or type(row.get("limitCount")) is not int:
            yield "limitCount", "라운드당 1회 한도가 필요합니다."
        if row.get("successRule") != rule:
            yield "successRule", "CardMovedToHand 성공 규칙이 필요합니다."
    seen = []
    statuses = set()
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "steps", "limit"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        when = branch.get("when")
        if family == "F6":
            if not isinstance(when, dict) or when.keys() != {"lockedCount"} or when["lockedCount"] not in COMPOSITE_LOCKED_COUNTS:
                yield path + ".when", "분기 조건이 잘못되었습니다."
                continue
            if when["lockedCount"] in seen:
                yield path + ".when", "중복 분기입니다."
            seen.append(when["lockedCount"])
        elif when != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
            continue
        limit = "ActiveSameDefinition" if family == "F9" else None
        if (limit is None and "limit" in branch) or branch.get("limit") != limit:
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        steps = branch.get("steps")
        if not isinstance(steps, list) or not steps:
            yield path + ".steps", "비어 있지 않은 단계 배열이 필요합니다."
            continue
        for j, step in enumerate(steps):
            if not isinstance(step, dict):
                yield f"{path}.steps[{j}]", "단계 객체가 필요합니다."
                continue
            yield from validate_class_family_step(family, step, f"{path}.steps[{j}]")
            if step.get("op") == "ApplyStatus" and isinstance(step.get("statusId"), str):
                statuses.add(step["statusId"])
        if [s.get("op") if isinstance(s, dict) else None for s in steps] != COMPOSITE_FAMILY_OPS[family]:
            yield path + ".steps", "조건에 맞는 효과 단계와 순서가 필요합니다."
    expected_branches = 2 if family == "F6" else 1
    if len(branches) != expected_branches or (family == "F6" and sorted(seen) != sorted(COMPOSITE_LOCKED_COUNTS)):
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."
    if len(statuses) > 1:
        yield "branches", "대상 수 분기는 같은 상태를 부여해야 합니다."


def valid_id_list(value, minimum: int) -> bool:
    return (isinstance(value, list) and len(value) >= minimum
            and all(isinstance(v, str) and v.strip() for v in value) and len(set(value)) == len(value))


def validate_skill_branch_frame(branch, path):
    """F10~F13 분기 공통 틀: 허용 키, 분기 한도 금지. 계속 검사할 수 있으면 True."""
    if branch.keys() - {"target", "when", "steps", "limit"}:
        yield path, "분기 객체 또는 필드가 잘못되었습니다."
        return
    if "limit" in branch:
        yield path + ".limit", "분기 적용 한도가 잘못되었습니다."


def validate_single_step_family(family, row, branches):
    """F10 융합 레시피 선택, F12 버린 더미 융합 재료 회수, F13 뽑을 더미 위 검사 (RD-18 §6.4)."""
    if len(branches) != 1:
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        frame = list(validate_skill_branch_frame(branch, path))
        yield from frame
        if frame and frame[0][0] == path:
            continue
        if branch.get("when") != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
            continue
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        op = step.get("op")
        if family == "F10":
            if op != "Fuse":
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            expected = {"op", "recipeIds"}
            recipes = step.get("recipeIds")
            if not valid_id_list(recipes, 1):
                yield step_path + ".recipeIds", "중복 없는 융합 레시피 ID 1개 이상이 필요합니다."
            elif row.get("id") in OFFICIAL_FUSION_RECIPES and recipes != OFFICIAL_FUSION_RECIPES[row["id"]]:
                yield step_path + ".recipeIds", "승인된 레시피 목록과 정확히 일치해야 합니다 (FIX-02)."
        else:
            if op != "MoveToHand":
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            expected = {"op", "cardFilter"} | ({"depth"} if family == "F13" else set())
            if step.get("cardFilter") != "FusionMaterialMonsterCard":
                yield step_path + ".cardFilter", "FusionMaterialMonsterCard만 허용됩니다."
            if family == "F13" and not (type(step.get("depth")) is int and step["depth"] == 3):
                yield step_path + ".depth", "depth는 정수 3이어야 합니다 (FIX-01)."
        if step.keys() != expected:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_sequence_value(field, value, after, duration):
    if field in ("amount", "maxAmount", "amountPerRemoved"):
        if not positive_int(value):
            return "양의 32비트 정수가 필요합니다."
    elif field == "statusId":
        if not isinstance(value, str) or not value.strip():
            return "참조 ID가 필요합니다."
    elif field == "duration":
        if duration is None or value != duration:
            return "능력치 강화 수명이 잘못되었습니다."
    elif field == "mode":
        if value != "SkillDamageFormula":
            return "SkillDamageFormula가 필요합니다."
    elif field == "all":
        if value is not True:
            return "all: true가 필요합니다."
    elif field == "cardFilter":
        if value != COMMON_SKILL_CARD_FILTER:
            return "CommonNonMonsterSkillCard만 허용됩니다 (RD-18 §6.10)."
    elif field == "after":
        if value != after:
            if after == "Healed":
                return "선행 회복 결과 조건은 Healed여야 합니다 (RD-18 §6.8)."
            return "선행 피해 결과 조건이 잘못되었습니다."
    return None


def validate_sequence_family(row, branches):
    """F11 지정 대상 순차 효과: 승인 형태 13종(ELE 6 + BEA 3 + HOL 4)만 허용한다 (RD-18 §6.4·§6.8)."""
    official_amounts = OFFICIAL_SEQUENCE_AMOUNTS.get(row.get("id"))
    exact_when = OFFICIAL_SEQUENCE_WHEN_EXACT.get(row.get("id"))
    if len(branches) != 1:
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "steps", "limit"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 2:
            yield path + ".steps", "단계 2개가 필요합니다."
            continue
        bad = [j for j, step in enumerate(steps) if not isinstance(step, dict)]
        for j in bad:
            yield f"{path}.steps[{j}]", "단계 객체가 필요합니다."
        if bad:
            continue
        key = tuple(v if isinstance(v, str) else None for step in steps for v in (step.get("op"), step.get("to")))
        shape = SEQUENCE_SHAPES.get(key)
        if shape is None:
            yield path + ".steps", "승인된 순차 효과 형태와 일치하지 않습니다."
            continue
        shape_owner = SEQUENCE_SHAPE_OWNERS.get(key)
        if shape_owner is not None and row.get("id") != shape_owner:
            yield path + ".steps", f"이 순차 효과 형태는 {shape_owner} 전용입니다 (RD-18 §6.10 FIX-08)."
            continue
        allowed_whens, limit, fields, after, duration = shape
        when_val = branch.get("when")
        if exact_when is not None:
            if when_val != exact_when:
                yield path + ".when", "분기 조건이 잘못되었습니다."
        elif when_val not in allowed_whens:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        if (limit is None and "limit" in branch) or branch.get("limit") != limit:
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        for j, (step, expected) in enumerate(zip(steps, fields)):
            step_path = f"{path}.steps[{j}]"
            for field in sorted((expected & step.keys()) - {"op", "to"}):
                message = validate_sequence_value(field, step[field], after, duration)
                if message:
                    yield f"{step_path}.{field}", message
                elif field == "amount" and official_amounts is not None and step[field] != official_amounts[j]:
                    yield f"{step_path}.amount", f"공식 수치 {official_amounts[j]}와 다릅니다 (RD-15 R3-D)."
            if step.keys() != expected:
                yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_multi_heal_family(branches):
    """RD-18 §6.8 F19: 다중 대상 회복(SelectedHealableAllies, HK03) 패밀리 (D-2·FIX-03)."""
    if len(branches) != 1:
        yield "branches", "분기 1개가 필요합니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "minTargets", "maxTargets", "steps"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        if branch.get("when") != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        if type(branch.get("minTargets")) is not int or branch["minTargets"] != 1:
            yield path + ".minTargets", "F19 minTargets는 정수 1이어야 합니다 (RD-18 §6.8)."
        if type(branch.get("maxTargets")) is not int or branch["maxTargets"] != 2:
            yield path + ".maxTargets", "F19 maxTargets는 정수 2여야 합니다 (RD-18 §6.8)."
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        if step.get("op") != "Heal":
            yield step_path + ".op", "승인된 단계 연산이 필요합니다."
            continue
        if not positive_int(step.get("amount")):
            yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
        if step.keys() != {"op", "amount"}:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_revive_family(branches):
    """RD-18 §6.8 F20: 부활(SelectedReviveCandidate, RK01~04) 패밀리 (D-3·FIX-04)."""
    if len(branches) != 1:
        yield "branches", "분기 1개가 필요합니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "steps"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        if branch.get("when") != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        if step.get("op") != "Revive":
            yield step_path + ".op", "승인된 단계 연산이 필요합니다."
            continue
        cf = step.get("candidateFilter")
        if cf not in F20_CANDIDATE_FILTERS:
            yield step_path + ".candidateFilter", "승인된 candidateFilter가 필요합니다 (RD-18 §6.8)."
        if cf == "OriginalCostAtMost":
            mc = step.get("maxCost")
            if type(mc) is not int or mc < 0 or mc > 2147483647:
                yield step_path + ".maxCost", "OriginalCostAtMost는 0 이상 정수 maxCost가 필요합니다 (RD-18 §6.8)."
        elif "maxCost" in step:
            yield step_path + ".maxCost", "maxCost는 OriginalCostAtMost 전용 필드입니다 (RD-18 §6.8)."
        if "onRevived" in step:
            follow = step.get("onRevived")
            if (not isinstance(follow, list) or len(follow) != 1 or not isinstance(follow[0], dict)
                    or follow[0].keys() != {"op", "amount"} or follow[0].get("op") != "Shield"
                    or not positive_int(follow[0].get("amount"))):
                yield step_path + ".onRevived", "onRevived는 부활한 결과 개체에만 적용하는 Shield 단계 1개가 필요합니다 (RD-18 §6.8)."
        allowed_step_keys = {"op", "candidateFilter"} | ({"maxCost"} if "maxCost" in step else set()) | (
            {"onRevived"} if "onRevived" in step else set()
        )
        if step.keys() - allowed_step_keys:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_common_skill_recall_family(row, branches):
    """RD-18 §6.10 F22: 버린 더미 공용 비몬스터 스킬 회수(SelectedDiscardCommonSkill, EFF.COM.G23 전용) 패밀리 (D-2·FIX-08)."""
    if row.get("id") != F22_EFFECT_ID:
        yield "branches", f"F22 버린 더미 공용 스킬 회수는 {F22_EFFECT_ID} 전용입니다 (RD-18 §6.10 FIX-08)."
    if len(branches) != 1:
        yield "branches", "분기 1개가 필요합니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if not isinstance(branch, dict) or branch.keys() - {"target", "when", "steps"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        if branch.get("when") != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        if step.get("op") != "MoveToHand":
            yield step_path + ".op", "승인된 단계 연산이 필요합니다."
            continue
        if step.get("cardFilter") != COMMON_SKILL_CARD_FILTER:
            yield step_path + ".cardFilter", "CommonNonMonsterSkillCard만 허용됩니다 (RD-18 §6.10)."
        if step.keys() != {"op", "cardFilter"}:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def hol_card_contract_errors(rec_id: str, row: dict):
    """RD-15 R3-E · RD-18 §6.8 (IMP-039D FIX-05): 공식 HOL 카드 34종 고정 검증."""
    if not rec_id.startswith("RD15_C_HOL_") or rec_id in START_DECK_CARDS:
        return
    spec = OFFICIAL_HOL_CARDS.get(rec_id)
    if spec is None:
        yield "id", f"공식 HOL 카드 34종에 등록되지 않은 ID입니다 (RD-18 §6.8)."
        return
    exp_name, exp_kind, exp_cost, exp_ref, exp_exhaust = spec
    if row.get("displayName") != exp_name:
        yield "displayName", f"공식 HOL 카드 '{rec_id}'의 displayName은 '{exp_name}'여야 합니다."
    if row.get("kind") != exp_kind:
        yield "kind", f"공식 HOL 카드 '{rec_id}'의 kind는 '{exp_kind}'여야 합니다."
    if row.get("classId") != "CLASS.HOL":
        yield "classId", f"공식 HOL 카드 '{rec_id}'의 classId는 'CLASS.HOL'이어야 합니다."
    if type(row.get("cost")) is not int or row.get("cost") != exp_cost:
        yield "cost", f"공식 HOL 카드 '{rec_id}'의 cost는 {exp_cost}여야 합니다."
    if exp_kind == "Monster":
        if row.get("monsterId") != exp_ref:
            yield "monsterId", f"공식 HOL 카드 '{rec_id}'의 monsterId는 '{exp_ref}'여야 합니다."
        allowed = {"id", "displayName", "kind", "classId", "cost", "monsterId", "exhaust", "poolId"}
    else:
        if row.get("effectId") != exp_ref:
            yield "effectId", f"공식 HOL 카드 '{rec_id}'의 effectId는 '{exp_ref}'여야 합니다."
        allowed = {"id", "displayName", "kind", "classId", "cost", "effectId", "exhaust", "poolId"}
    if exp_exhaust:
        if row.get("exhaust") is not True:
            yield "exhaust", f"공식 HOL 카드 '{rec_id}'는 exhaust: true가 필수입니다 (RD-15 R3-E, FIX-05)."
    elif "exhaust" in row:
        yield "exhaust", f"공식 HOL 카드 '{rec_id}'는 Exhaust가 금지된 카드입니다 (RD-15 R3-E, FIX-05)."
    for extra in sorted(row.keys() - allowed):
        yield extra, f"공식 HOL 카드 '{rec_id}'에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.8)."


def hol_effect_contract_errors(rec_id: str, row: dict):
    """RD-15 R3-E · RD-18 §6.8 (IMP-039D FIX-01~04): 공식 HOL 효과 16종 고정 검증."""
    if not rec_id.startswith("EFF.HOL.") or rec_id in START_SKILL_EFFECTS:
        return
    if rec_id in OFFICIAL_HOL_SINGLE_EFFECTS:
        exp_kind, exp_amt, exp_scope, exp_filter = OFFICIAL_HOL_SINGLE_EFFECTS[rec_id]
        if row.get("kind") != exp_kind:
            yield "kind", f"공식 HOL 효과 '{rec_id}'의 kind는 '{exp_kind}'여야 합니다 (RD-18 §6.8)."
        if row.get("applicationMode") != "Grant":
            yield "applicationMode", f"공식 HOL 효과 '{rec_id}'의 applicationMode는 'Grant'여야 합니다."
        if type(row.get("amount")) is not int or row.get("amount") != exp_amt:
            yield "amount", f"공식 HOL 효과 '{rec_id}'의 amount는 {exp_amt}여야 합니다."
        if row.get("triggerEvent") != "CardPlayConfirmed":
            yield "triggerEvent", f"공식 HOL 효과 '{rec_id}'의 triggerEvent는 'CardPlayConfirmed'여야 합니다."
        if row.get("targetScope") != exp_scope:
            yield "targetScope", f"공식 HOL 효과 '{rec_id}'의 targetScope는 '{exp_scope}'여야 합니다."
        allowed = {"id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope"}
        if exp_filter is not None:
            allowed.add("sourceFilter")
            if row.get("sourceFilter") != exp_filter:
                yield "sourceFilter", f"공식 HOL 효과 '{rec_id}'의 sourceFilter는 '{exp_filter}'여야 합니다."
        for extra in sorted(row.keys() - allowed):
            yield extra, f"공식 HOL 효과 '{rec_id}'에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.8)."
        return
    if rec_id in OFFICIAL_HOL_COMPOSITE_EFFECTS:
        if row.get("kind") != "Composite":
            yield "kind", f"공식 HOL 효과 '{rec_id}'는 Composite여야 합니다 (RD-18 §6.8)."
            return
        expected_branches = OFFICIAL_HOL_COMPOSITE_EFFECTS[rec_id]
        if json.dumps(row.get("branches"), sort_keys=True, ensure_ascii=False) != json.dumps(expected_branches, sort_keys=True, ensure_ascii=False):
            yield "branches", f"공식 HOL 효과 '{rec_id}'의 branches가 승인된 공식 계약과 일치하지 않습니다 (RD-15 R3-E, RD-18 §6.8)."
        return
    yield "id", f"공식 HOL 효과 16종에 등록되지 않은 ID입니다 (RD-18 §6.8)."


def validate_bea_skill_family(row, branches):
    """RD-18 §6.6 F16: BEA 진화 진행(GK01)·진화 후 영구 ATK(GK03)·진화 조건 피해(GK06) 3종 단일 단계 패밀리 (FIX-03)."""
    official_amount = OFFICIAL_BEA_SINGLE_AMOUNTS.get(row.get("id"))
    if len(branches) != 1:
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "steps", "limit"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        target = branch.get("target")
        when = branch.get("when")
        expected_limit = "OncePerStage" if target == "SelectedActiveIncompleteAlly" else (
            "OncePerEntity" if target == "SelectedEvolvedAlly" else None
        )
        if target == "SelectedEnemy":
            if when != {"precondition": "LivingEvolvedAlly"}:
                yield path + ".when", "분기 조건이 잘못되었습니다."
        elif when != {}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        if (expected_limit is None and "limit" in branch) or branch.get("limit") != expected_limit:
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        op = step.get("op")
        if target == "SelectedActiveIncompleteAlly":
            if op != "AdvanceEvolutionProgress":
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            expected = {"op", "amount"}
            if type(step.get("amount")) is not int or step["amount"] != 1:
                yield step_path + ".amount", "AdvanceEvolutionProgress amount는 정수 1이어야 합니다 (RD-18 §6.6)."
        elif target == "SelectedEvolvedAlly":
            if op != "AllyAtkAdd":
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            expected = {"op", "amount", "duration"}
            if not positive_int(step.get("amount")):
                yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
            elif official_amount is not None and step["amount"] != official_amount:
                yield step_path + ".amount", f"공식 수치 {official_amount}와 다릅니다 (RD-15 R3-D)."
            if step.get("duration") != "EntityOrBattleEnd":
                yield step_path + ".duration", "능력치 강화 수명이 잘못되었습니다."
        else:
            if op != "Damage":
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            expected = {"op", "amount", "mode"}
            if not positive_int(step.get("amount")):
                yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
            elif official_amount is not None and step["amount"] != official_amount:
                yield step_path + ".amount", f"공식 수치 {official_amount}와 다릅니다 (RD-15 R3-D)."
            if step.get("mode") != "SkillDamageFormula":
                yield step_path + ".mode", "SkillDamageFormula가 필요합니다."
        if step.keys() != expected:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def validate_round_ally_evolution_family(row, branches):
    """RD-18 §6.6 F17: 라운드 최초 유효 아군 진화 반응 드로우(GK04) 패밀리 (FIX-04)."""
    official_amount = OFFICIAL_BEA_SINGLE_AMOUNTS.get(row.get("id"))
    if len(branches) != 1:
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if branch.keys() - {"target", "when", "limit", "expireAt", "steps"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        if branch.get("when") != {"trigger": "FirstValidAllyEvolution"}:
            yield path + ".when", "분기 조건이 잘못되었습니다."
        if branch.get("limit") != "OncePerRoundRegistrationAndTrigger":
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        if branch.get("expireAt") != "AfterRoundEndEvolution":
            yield path + ".expireAt", "만료 시점은 AfterRoundEndEvolution이어야 합니다 (RD-18 §6.6)."
        steps = branch.get("steps")
        if not isinstance(steps, list) or len(steps) != 1:
            yield path + ".steps", "단계 1개가 필요합니다."
            continue
        step, step_path = steps[0], path + ".steps[0]"
        if not isinstance(step, dict):
            yield step_path, "단계 객체가 필요합니다."
            continue
        if step.get("op") != "Draw":
            yield step_path + ".op", "승인된 단계 연산이 필요합니다."
            continue
        if step.get("to") != "Player":
            yield step_path + ".to", "대상은 Player여야 합니다."
        if not positive_int(step.get("amount")):
            yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
        elif official_amount is not None and step["amount"] != official_amount:
            yield step_path + ".amount", f"공식 수치 {official_amount}와 다릅니다 (RD-15 R3-D)."
        if step.keys() != {"op", "to", "amount"}:
            yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."


def skill_composite_family(row) -> str | None:
    branches = row.get("branches") if row.get("kind") == "Composite" else None
    family = composite_family(branches) if isinstance(branches, list) and branches else None
    return family if family in SKILL_ONLY_COMPOSITE_FAMILIES else None


def validate_composite(row):
    if row.get("kind") != "Composite":
        if row.get("id") in OFFICIAL_BEA_SHAPES:
            yield "kind", f"공식 BEA 효과 '{row.get('id')}'는 Composite여야 합니다 (RD-15 R3-D, RD-18 §6.4·§6.6 PM-FIX-01)."
        if row.get("id") in OFFICIAL_MONSTER_FAMILIES:
            yield "kind", (f"공식 몬스터 복합 특성 '{row.get('id')}'는 Composite {OFFICIAL_MONSTER_FAMILIES[row.get('id')]}여야 합니다 "
                           "(RD-18 §6.5·§6.7 FIX-04).")
        if "branches" in row:
            yield "branches", "Composite 전용 필드입니다."
        return
    branches = row.get("branches")
    family = composite_family(branches) if isinstance(branches, list) and branches else None
    allow_f7_limit = family == "F7" and row.get("id") not in F7_EXHAUST_LIMIT_OMITTED_IDS
    allowed_root = ({"id", "displayName", "kind", "branches"} | (COMPOSITE_LIMIT_FIELDS if allow_f7_limit else set())
                    | MONSTER_FAMILY_ROOT_FIELDS.get(family, set())
                    | ({"triggerEvent", "targetScope"} if family == traps.TRAP_FAMILY else set()))
    for field in sorted(row.keys() - allowed_root):
        yield field, "복합 효과 루트에서 허용되지 않는 필드입니다."
    if not isinstance(branches, list) or not branches:
        yield "branches", "비어 있지 않은 분기 배열이 필요합니다."
        return
    if family == traps.TRAP_FAMILY:
        if not traps.is_trap_effect(row):
            yield "triggerEvent", "TrapTriggered 묶음은 함정 발동 조건이 필요합니다 (DR-03)."
        return
    if row.get("id") in OFFICIAL_FUSION_RECIPES and family != "F10":
        yield "branches", "공식 융합 스킬은 F10 융합 레시피 선택이어야 합니다 (FIX-02)."
    bea_shape = OFFICIAL_BEA_SHAPES.get(row.get("id"))
    if bea_shape and (family != bea_shape[0] or bea_shape_signature(family, branches) != bea_shape[1]):
        yield "branches", (f"공식 BEA 효과 '{row.get('id')}'는 승인된 {bea_shape[0]} 형태({bea_shape[1]})여야 합니다 "
                           "(RD-15 R3-D, RD-18 §6.4·§6.6 PM-FIX-01).")
    monster_family = OFFICIAL_MONSTER_FAMILIES.get(row.get("id"))
    if monster_family and family != monster_family:
        yield "branches", f"공식 몬스터 복합 특성 '{row.get('id')}'는 승인된 {monster_family} 형태여야 합니다 (RD-18 §6.5·§6.7 FIX-04)."
    if family in MONSTER_COMPOSITE_FAMILIES:
        yield from validate_monster_family(family, row, branches)
        return
    if family == "F11":
        yield from validate_sequence_family(row, branches)
        return
    if family == "F16":
        yield from validate_bea_skill_family(row, branches)
        return
    if family == "F17":
        yield from validate_round_ally_evolution_family(row, branches)
        return
    if family == "F19":
        yield from validate_multi_heal_family(branches)
        return
    if family == "F20":
        yield from validate_revive_family(branches)
        return
    if family == "F22":
        yield from validate_common_skill_recall_family(row, branches)
        return
    if family in ELE_SINGLE_STEP_FAMILIES:
        yield from validate_single_step_family(family, row, branches)
        return
    if family is not None:
        yield from validate_class_family(family, row, branches)
        return
    seen = set()
    for i, branch in enumerate(branches):
        path = f"branches[{i}]"
        if not isinstance(branch, dict) or branch.keys() - {"target", "when", "steps", "limit"}:
            yield path, "분기 객체 또는 필드가 잘못되었습니다."
            continue
        if branch.get("target") != "SelectedLivingAlly":
            yield path + ".target", "SelectedLivingAlly가 필요합니다."
        when = branch.get("when")
        if not isinstance(when, dict) or any(
            key not in {"subject", "hp", "element"} or value not in
            {"subject": COMPOSITE_SUBJECTS, "hp": ("Full", "BelowMax"), "element": COMPOSITE_ELEMENTS}[key]
            for key, value in when.items()
        ):
            yield path + ".when", "분기 조건이 잘못되었습니다."
            continue
        key = (when.get("subject"), when.get("hp"), when.get("element"))
        if key in seen:
            yield path + ".when", "중복 분기입니다."
        seen.add(key)
        subject, hp, element = key
        limit = "OncePerEntity" if subject else None if hp else "ActiveSameDefinition"
        if (limit is None and "limit" in branch) or branch.get("limit") != limit:
            yield path + ".limit", "분기 적용 한도가 잘못되었습니다."
        steps = branch.get("steps")
        if not isinstance(steps, list) or not steps:
            yield path + ".steps", "비어 있지 않은 단계 배열이 필요합니다."
            continue
        for j, step in enumerate(steps):
            step_path = f"{path}.steps[{j}]"
            if not isinstance(step, dict):
                yield step_path, "단계 객체가 필요합니다."
                continue
            op = step.get("op")
            if op in ("Heal", "Shield", "Damage", "AllyAtkAdd", "MaxHpAdd", "DefAdd"):
                expected = {"op", "amount"}
                if type(step.get("amount")) is not int or not 1 <= step["amount"] <= 2147483647:
                    yield step_path + ".amount", "양의 32비트 정수가 필요합니다."
                if op in ("AllyAtkAdd", "MaxHpAdd", "DefAdd"):
                    expected.add("duration")
                    if key == (None, None, None):
                        life = F1_UNCONDITIONAL_OVERRIDES.get(row.get("id"), F1_UNCONDITIONAL_DEFAULT)[1]
                    else:
                        life = "RoundEnd" if subject is None else "EntityOrBattleEnd"
                    if step.get("duration") != life:
                        yield step_path + ".duration", "능력치 강화 수명이 잘못되었습니다."
            elif op == "TransformElement":
                expected = {"op", "formCardId"}
            elif op == "ActivateEvolution":
                expected = {"op", "pathId"}
            elif op == "GrantDeathTrait":
                expected = {"op", "duration", "deathTargets", "followUp"}
                if step.get("duration") != "EntityOrBattleEnd" or step.get("deathTargets") != COMPOSITE_DEATH_TARGETS:
                    yield step_path, "사망 특성의 수명 또는 사망 원인별 대상이 잘못되었습니다."
                follow = step.get("followUp")
                if not isinstance(follow, dict) or follow.keys() != {"op", "mode", "amount"} or (
                    follow.get("op") != "Damage" or follow.get("mode") != "FixedShieldable"
                    or type(follow.get("amount")) is not int or not 1 <= follow["amount"] <= 2147483647
                ):
                    yield step_path + ".followUp", "Shield가 흡수하는 고정 피해 단계가 필요합니다."
            else:
                yield step_path + ".op", "승인된 단계 연산이 필요합니다."
                continue
            if step.keys() != expected:
                yield step_path, "연산별 필수·금지 필드가 일치하지 않습니다."
            for ref in expected & {"formCardId", "pathId"}:
                if not isinstance(step.get(ref), str) or not step[ref].strip():
                    yield step_path + "." + ref, "참조 ID가 필요합니다."
        ops = [entry.get("op") if isinstance(entry, dict) else None for entry in steps]
        expected_ops = {
            "Traitless": ["GrantDeathTrait"], "TransformableElemental": ["TransformElement"],
            "UnseededYoungWolf": ["ActivateEvolution"], "Other": ["MaxHpAdd", "AllyAtkAdd", "Shield"],
            "ElementEnhancementEligible": {
                "Fire": ["AllyAtkAdd"], "Water": ["Shield"], "Wind": ["AllyAtkAdd", "Shield"], "Earth": ["DefAdd"],
            }.get(element),
        }.get(subject, {"Full": ["Shield"], "BelowMax": ["Heal"]}.get(
            hp, [F1_UNCONDITIONAL_OVERRIDES.get(row.get("id"), F1_UNCONDITIONAL_DEFAULT)[0]]))
        if ops != expected_ops:
            yield path + ".steps", "조건에 맞는 효과 단계와 순서가 필요합니다."
    if seen not in COMPOSITE_FAMILIES:
        yield "branches", "승인된 배타 분기 구성과 일치하지 않습니다."


def composite_refs(row):
    branches = row.get("branches")
    if not isinstance(branches, list):
        return
    for i, branch in enumerate(branches):
        if not isinstance(branch, dict) or not isinstance(branch.get("steps"), list):
            continue
        for j, step in enumerate(branch["steps"]):
            if not isinstance(step, dict):
                continue
            op = step.get("op")
            path = f"branches[{i}].steps[{j}]"
            if op == "CreateToken" and "tokenChoices" in step:
                choices = step["tokenChoices"]
                # C# CompositeEffectSchema와 같이 형식이 맞는 후보 목록만 참조로 검사한다.
                if (isinstance(choices, list) and len(choices) >= 2
                        and all(isinstance(c, str) and c.strip() for c in choices) and len(set(choices)) == len(choices)):
                    for k, choice in enumerate(choices):
                        yield f"{path}.tokenChoices[{k}]", choice, "Token"
                if "tokenId" not in step:
                    continue
            if op == "Fuse":
                # C# CompositeEffectSchema와 같이 형식이 맞는 레시피 목록만 참조로 검사한다.
                if valid_id_list(step.get("recipeIds"), 1):
                    for k, recipe in enumerate(step["recipeIds"]):
                        yield f"{path}.recipeIds[{k}]", recipe, "FusionRecipe"
                continue
            if op == "TransformElement":
                field, kind = "formCardId", "Card"
            elif op == "ActivateEvolution":
                field, kind = "pathId", "EvolutionPath"
            elif op in ("ApplyStatus", "RemoveStatus"):
                field, kind = "statusId", "Status"
            elif op == "CreateToken":
                field, kind = "tokenId", "Token"
            else:
                continue
            if isinstance(step.get(field), str) and step[field].strip():
                yield f"{path}.{field}", step[field], kind


def validate_workbooks(paths: list[pathlib.Path], appendix_path: pathlib.Path = APPENDIX_PATH) -> dict:
    errors: list[str] = []
    pending_externals: list[dict] = []
    resolved_internal = 0
    registry = load_official_registry(appendix_path)

    if not paths:
        return {
            "ok": False,
            "is_full_official_catalog": False,
            "errors": ["검증할 staging .xlsx 파일이 없습니다."],
            "pending_external_references": [],
            "resolved_internal_references": 0,
            "table_counts": {},
        }

    global_ids: dict[str, tuple[str, str, str]] = {}
    table_rows: dict[str, dict[str, tuple[str, dict]]] = {}
    seen_domains: set[str] = set()

    for wb_path in paths:
        name = wb_path.name
        if not wb_path.is_file():
            errors.append(f"{wb_path}: 파일이 존재하지 않습니다.")
            continue
        if name not in DOMAIN_SPECS:
            errors.append(f"{name}: RD-18 §16.1에 승인되지 않은 staging 도메인 파일명입니다.")
            continue
        if name in seen_domains:
            errors.append(f"{name}: 중복 도메인 파일입니다.")
            continue
        seen_domains.add(name)
        issue_id, allowed_tables = DOMAIN_SPECS[name]

        book = openpyxl.load_workbook(wb_path, data_only=False, read_only=True)
        try:
            if not book.sheetnames:
                errors.append(f"{name}: 시트가 비어 있습니다.")
                continue
            for sheet_name in book.sheetnames:
                if sheet_name not in allowed_tables:
                    errors.append(f"{name}/{sheet_name}: 도메인({issue_id})이 소유하지 않은 시트입니다 (허용: {sorted(allowed_tables)}).")
                    continue
                try:
                    rows, _ = exporter.catalog_rows(book[sheet_name], f"{name}/{sheet_name}")
                except ValueError as err:
                    errors.append(str(err))
                    continue

                bucket = table_rows.setdefault(sheet_name, {})
                for idx, row in enumerate(rows):
                    rec_id = row.get("id")
                    disp = row.get("displayName")
                    kind = row.get("kind")
                    if not isinstance(rec_id, str) or not rec_id.strip():
                        errors.append(f"{name}/{sheet_name}[{idx}]: 필수 id 누락 또는 문자열 아님")
                        continue
                    if not isinstance(disp, str) or not disp.strip():
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 필수 displayName 누락")
                    if not isinstance(kind, str) or not kind.strip():
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 필수 kind 누락")
                    if is_legacy_or_forbidden(rec_id):
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 레거시 또는 금지 ID입니다.")
                        continue
                    expected_owner = resolve_row_owner(sheet_name, rec_id)
                    if expected_owner is not None and expected_owner != name:
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 소유권 충돌 (소유 도메인: {expected_owner}).")
                        continue
                    if rec_id in bucket:
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 테이블 내 중복 ID ({bucket[rec_id][0]} vs {name}).")
                        continue
                    if rec_id in global_ids:
                        prev_d, prev_t, _ = global_ids[rec_id]
                        errors.append(f"{name}/{sheet_name}/{rec_id}: 전역 중복 ID ({prev_d}/{prev_t} vs {name}/{sheet_name}).")
                        continue
                    sk = static_kind_for(sheet_name, kind if isinstance(kind, str) else "")
                    bucket[rec_id] = (name, row)
                    if sk:
                        global_ids[rec_id] = (name, sheet_name, sk)
        finally:
            book.close()

    def check_ref(src_domain: str, src_table: str, src_id: str, field: str, target_id: str, expected_kind: str) -> None:
        nonlocal resolved_internal
        if is_legacy_or_forbidden(target_id):
            errors.append(f"{src_domain}/{src_table}/{src_id}.{field}: 레거시/금지 ID '{target_id}' 참조 금지.")
            return
        if target_id in global_ids:
            _, _, actual_kind = global_ids[target_id]
            if actual_kind != expected_kind:
                errors.append(f"{src_domain}/{src_table}/{src_id}.{field}: '{target_id}' 종류 불일치 (기대 {expected_kind}, 실제 {actual_kind}).")
                return
            resolved_internal += 1
            return
        owner = resolve_external_owner(target_id, expected_kind)
        if owner == src_domain:
            errors.append(f"{src_domain}/{src_table}/{src_id}.{field}: 동일 도메인 내부 참조 '{target_id}'({expected_kind}) 누락.")
            return
        if target_id in registry:
            reg_kind = registry[target_id]
            if reg_kind != expected_kind:
                errors.append(f"{src_domain}/{src_table}/{src_id}.{field}: 공식 등록표 '{target_id}' 종류 불일치 (기대 {expected_kind}, 등록 {reg_kind}).")
                return
            pending_externals.append({
                "source_domain": src_domain,
                "source_table": src_table,
                "source_id": src_id,
                "field": field,
                "target_id": target_id,
                "expected_kind": expected_kind,
                "owner_domain": owner,
            })
            return
        errors.append(f"{src_domain}/{src_table}/{src_id}.{field}: 미등록 참조 '{target_id}'({expected_kind}).")

    def validate_eligible_floors(src_domain: str, rec_id: str, raw_val, min_f: int, max_f: int) -> list[int] | None:
        if not isinstance(raw_val, list) or len(raw_val) == 0:
            errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors: 비어 있지 않은 정수 배열이어야 합니다.")
            return None
        seen: set[int] = set()
        out: list[int] = []
        ok = True
        for i, item in enumerate(raw_val):
            if isinstance(item, bool) or not isinstance(item, int):
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 정수여야 합니다 ({item!r}).")
                ok = False
                continue
            if item < min_f or item > max_f:
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 허용 범위 [{min_f}, {max_f}] 밖 ({item}).")
                ok = False
                continue
            if item in seen:
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 중복 층 값 ({item}).")
                ok = False
                continue
            seen.add(item)
            out.append(item)
        return sorted(out) if ok else None

    def validate_limit_fields(dom: str, table: str, rec_id: str, row: dict, require_success: bool) -> None:
        if "limitScope" not in row and "limitCount" not in row:
            return
        scope = row.get("limitScope")
        if scope not in APPROVED_LIMIT_SCOPES:
            errors.append(f"{dom}/{table}/{rec_id}.limitScope: 허용되지 않은 값 '{scope}'.")
        elif scope != "None":
            cnt = row.get("limitCount")
            if isinstance(cnt, bool) or not isinstance(cnt, int) or cnt < 1:
                errors.append(f"{dom}/{table}/{rec_id}.limitCount: 1 이상 정수 필수.")
            if require_success or "successRule" in row:
                if not isinstance(row.get("successRule"), str) or not row["successRule"].strip():
                    errors.append(f"{dom}/{table}/{rec_id}.successRule: 한도 있는 항목은 successRule 필수.")
        elif "limitCount" in row:
            errors.append(f"{dom}/{table}/{rec_id}.limitCount: limitScope=None이면 limitCount 금지.")

    # ClassDef 검증 (PD-REV-01 A, D-114, RD-18 §12·§18)
    loaded_relics_for_class = table_rows.get("RelicDef", {})
    seen_start_relics: set[str] = set()
    for rec_id, (dom, row) in table_rows.get("ClassDef", {}).items():
        if not rec_id.startswith("CLASS."):
            errors.append(f"{dom}/ClassDef/{rec_id}.id: ClassDef ID는 'CLASS.' 접두사여야 합니다.")
        ckind = row.get("kind")
        if ckind not in ("Playable", "Reserved"):
            errors.append(f"{dom}/ClassDef/{rec_id}.kind: Playable 또는 Reserved여야 합니다.")
        if "startDeckSize" in row and (type(row["startDeckSize"]) is not int or row["startDeckSize"] != 10):
            errors.append(f"{dom}/ClassDef/{rec_id}.startDeckSize: 시작 덱 크기는 10이어야 합니다.")
        if "baseCrystal" in row and (type(row["baseCrystal"]) is not int or row["baseCrystal"] != 3):
            errors.append(f"{dom}/ClassDef/{rec_id}.baseCrystal: 기본 Crystal은 3이어야 합니다.")
        if "handLimit" in row and (type(row["handLimit"]) is not int or row["handLimit"] != 10):
            errors.append(f"{dom}/ClassDef/{rec_id}.handLimit: 손패 상한은 10이어야 합니다.")
        if "startRelicId" in row:
            srid = row["startRelicId"]
            if rec_id == "CLASS.NEU" or ckind != "Playable":
                errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: Playable 클래스만 startRelicId를 가질 수 있습니다 (PD-REV-01 A).")
            elif not isinstance(srid, str) or not srid.strip():
                errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "ClassDef", rec_id, "startRelicId", srid, "Relic")
                if srid in loaded_relics_for_class:
                    rk = loaded_relics_for_class[srid][1].get("kind")
                    if rk != "Starter":
                        errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: Starter 종류의 RelicDef여야 합니다 (실제: {rk}, PD-REV-01 A).")
                elif srid in OFFICIAL_RELIC_SPECS and OFFICIAL_RELIC_SPECS[srid][0] != "Starter":
                    errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: Starter 종류의 RelicDef여야 합니다 (실제: {OFFICIAL_RELIC_SPECS[srid][0]}, PD-REV-01 A).")
                if srid in seen_start_relics:
                    errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: 시작 유물 '{srid}'가 다른 클래스와 중복 연결되었습니다 (PD-REV-01 A).")
                else:
                    seen_start_relics.add(srid)
                if rec_id in OFFICIAL_CLASS_STARTER_RELICS and srid != OFFICIAL_CLASS_STARTER_RELICS[rec_id]:
                    errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: 공식 클래스 '{rec_id}'의 startRelicId는 '{OFFICIAL_CLASS_STARTER_RELICS[rec_id]}'여야 합니다 (PD-REV-01 A).")
        elif ckind == "Playable":
            errors.append(f"{dom}/ClassDef/{rec_id}.startRelicId: Playable ClassDef는 startRelicId가 필수입니다 (PD-REV-01 A).")
    if table_rows.get("ClassDef") and loaded_relics_for_class:
        for rid, (rdom, rrow) in loaded_relics_for_class.items():
            if rrow.get("kind") == "Starter" and rid not in seen_start_relics:
                errors.append(f"{rdom}/RelicDef/{rid}.id: 시작 유물 '{rid}'가 어떤 Playable ClassDef.startRelicId에도 연결되지 않았습니다 (PD-REV-01 A).")

    # AllyMonsterDef 검증 (RD-18 §5·§6.3). 능력치·종류·클래스와 특성 참조 형식.
    for rec_id, (dom, row) in table_rows.get("AllyMonsterDef", {}).items():
        if row.get("kind") not in ALLY_MONSTER_KINDS:
            errors.append(f"{dom}/AllyMonsterDef/{rec_id}.kind: 허용되지 않은 종류 {row.get('kind')!r} (Normal/Token/Fusion/Evolution).")
        class_id = row.get("classId")
        if not isinstance(class_id, str) or not class_id.strip():
            errors.append(f"{dom}/AllyMonsterDef/{rec_id}.classId: 필수 문자열입니다.")
        elif class_id != "COM":
            if class_id.startswith("CLASS."):
                check_ref(dom, "AllyMonsterDef", rec_id, "classId", class_id, "Class")
            else:
                errors.append(f"{dom}/AllyMonsterDef/{rec_id}.classId: CLASS.* / COM 형식이어야 합니다.")
        for stat, low in (("hp", 1), ("atk", 0), ("def", 0)):
            if type(row.get(stat)) is not int or row[stat] < low:
                errors.append(f"{dom}/AllyMonsterDef/{rec_id}.{stat}: {low} 이상 정수가 필요합니다.")
        validate_limit_fields(dom, "AllyMonsterDef", rec_id, row, require_success=False)
        for field, message in monster_attribute_errors(rec_id, row):
            errors.append(f"{dom}/AllyMonsterDef/{rec_id}.{field}: {message}")
        if "effectId" in row and "effectIds" in row:
            errors.append(f"{dom}/AllyMonsterDef/{rec_id}.effectIds: effectId와 동시에 지정할 수 없습니다.")
        if "effectId" in row:
            eid = row["effectId"]
            if not isinstance(eid, str) or not eid.strip():
                errors.append(f"{dom}/AllyMonsterDef/{rec_id}.effectId: 비어 있지 않은 문자열이어야 합니다.")
            elif eid in APPROVED_HANDLERS:
                if eid in HANDLER_CLASSES and class_id not in HANDLER_CLASSES[eid]:
                    errors.append(f"{dom}/AllyMonsterDef/{rec_id}.effectId: '{eid}'는 {'/'.join(HANDLER_CLASSES[eid])} 아군만 가질 수 있습니다.")
            else:
                check_ref(dom, "AllyMonsterDef", rec_id, "effectId", eid, "Effect")
        if "effectIds" in row:
            ids = row["effectIds"]
            if not isinstance(ids, list) or len(ids) < 2:
                errors.append(f"{dom}/AllyMonsterDef/{rec_id}.effectIds: 원소 2개 이상의 배열이어야 합니다 (특성 1개는 effectId).")
            else:
                seen_ids: set[str] = set()
                for i, item in enumerate(ids):
                    where = f"{dom}/AllyMonsterDef/{rec_id}.effectIds[{i}]"
                    if not isinstance(item, str) or not item.strip():
                        errors.append(f"{where}: 비어 있지 않은 문자열이어야 합니다.")
                    elif item in APPROVED_HANDLERS:
                        errors.append(f"{where}: HandlerId '{item}'는 effectIds에 넣을 수 없습니다.")
                    elif item in seen_ids:
                        errors.append(f"{where}: 중복 효과 '{item}'.")
                    else:
                        seen_ids.add(item)
                        check_ref(dom, "AllyMonsterDef", rec_id, f"effectIds[{i}]", item, "Effect")

    def curse_card_kind_error(dom: str, table: str, rec_id: str, target: str) -> None:
        """RD-18 §11 (IMP-039E FIX-01): 적재된 curseCardId 대상은 kind Curse·classId CUR여야 한다. 미적재는 기존 보류 계약을 따른다."""
        loaded = table_rows.get("CardDef", {}).get(target)
        if loaded is not None and (loaded[1].get("kind") != "Curse" or loaded[1].get("classId") != "CUR"):
            errors.append(f"{dom}/{table}/{rec_id}.curseCardId: '{target}'는 저주 카드(kind Curse·classId CUR)여야 합니다 (RD-18 §11, FIX-01).")

    # BossPatternDef·정예 L3 EnemyDef 저주 생성 참조 (RD-18 §11 FIX-01, §6.12 IMP-041A): 전체 카탈로그와 같은 CUR_001·저주 카드 판정
    for curse_table in ("BossPatternDef", "EnemyDef"):
        for rec_id, (dom, row) in table_rows.get(curse_table, {}).items():
            if "curseCardId" in row:
                if not isinstance(row["curseCardId"], str) or not row["curseCardId"].strip():
                    errors.append(f"{dom}/{curse_table}/{rec_id}.curseCardId: 비어 있지 않은 문자열이어야 합니다.")
                else:
                    check_ref(dom, curse_table, rec_id, "curseCardId", row["curseCardId"], "Card")
                    if row["curseCardId"] != "CUR_001":
                        errors.append(f"{dom}/{curse_table}/{rec_id}.curseCardId: 전투 생성 저주는 CUR_001만 허용됩니다.")
                    curse_card_kind_error(dom, curse_table, rec_id, row["curseCardId"])

    # RD-18 §6.12 (IMP-041A D-1·D-2·FIX-01~05): 일반·정예 적 행 — 능력치, 효과·소환 참조, 공식 20종 고정, 공식 ID 공간 미등록 거부
    for rec_id, (dom, row) in table_rows.get("EnemyDef", {}).items():
        for stat, low in (("hp", 1), ("atk", 0), ("def", 0)):
            if type(row.get(stat)) is not int or row[stat] < low:
                errors.append(f"{dom}/EnemyDef/{rec_id}.{stat}: {low} 이상 정수여야 합니다.")
        if "effectId" in row:
            effect_ref = row["effectId"]
            if not isinstance(effect_ref, str) or not effect_ref.strip():
                errors.append(f"{dom}/EnemyDef/{rec_id}.effectId: 비어 있지 않은 문자열이어야 합니다.")
            elif effect_ref not in APPROVED_HANDLERS:
                check_ref(dom, "EnemyDef", rec_id, "effectId", effect_ref, "Effect")
        if "summonEnemyId" in row:
            if not isinstance(row["summonEnemyId"], str) or not row["summonEnemyId"].strip():
                errors.append(f"{dom}/EnemyDef/{rec_id}.summonEnemyId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EnemyDef", rec_id, "summonEnemyId", row["summonEnemyId"], "Enemy")
        for field, message in enemy_row_errors(rec_id, row):
            errors.append(f"{dom}/EnemyDef/{rec_id}.{field}: {message}")
        for field, message in boss_enemy_row_errors(rec_id, row):
            errors.append(f"{dom}/EnemyDef/{rec_id}.{field}: {message}")

    # RD-18 §6.13 (IMP-041B FIX-01~06·PM-01~02): 공식 BossPatternDef 5종·steps[] 중첩 참조·1:1 연결·소환/저주 검증
    seen_boss_ids: set[str] = set()
    loaded_enemies = table_rows.get("EnemyDef", {})
    for rec_id, (dom, row) in table_rows.get("BossPatternDef", {}).items():
        brefs, berrors = boss_pattern_row_errors(rec_id, row)
        for field, message in berrors:
            errors.append(f"{dom}/BossPatternDef/{rec_id}.{field}: {message}")
        for field, target, kind in brefs:
            check_ref(dom, "BossPatternDef", rec_id, field, target, kind)
            if field == "bossId":
                if target in seen_boss_ids:
                    errors.append(f"{dom}/BossPatternDef/{rec_id}.bossId: bossId '{target}'가 다른 BossPatternDef와 중복됩니다 (1:1 연결, RD-18 §6.13 FIX-01).")
                else:
                    seen_boss_ids.add(target)
                if target in loaded_enemies and loaded_enemies[target][1].get("kind") != "Boss":
                    errors.append(f"{dom}/BossPatternDef/{rec_id}.bossId: bossId는 Boss 종류의 EnemyDef여야 합니다 (실제: {loaded_enemies[target][1].get('kind')}).")
            elif field.endswith(".spawnEnemyId"):
                if target in loaded_enemies and loaded_enemies[target][1].get("kind") != "Normal":
                    errors.append(f"{dom}/BossPatternDef/{rec_id}.{field}: 보스 소환 대상은 Normal 종류의 EnemyDef여야 합니다 (실제: {loaded_enemies[target][1].get('kind')}, RD-18 §6.13 FIX-04).")
            elif field.endswith(".curseCardId"):
                curse_card_kind_error(dom, "BossPatternDef", rec_id, target)

    # RD-18 §6.14 (IMP-041C FIX-01·03~05): 공식 EncounterDef 25종 — C# EncounterDataSchema와 같은 자료형·편성 구조·생성 제한·정확값 판정과
    # enemyIds/queueEnemyIds 모든 원소의 EnemyDef 참조 3상태(발생 횟수 단위, 원소 위치 field). 종류·제한 교차 규칙은 적재된 EnemyDef 원소만 판정한다.
    for rec_id, (dom, row) in table_rows.get("EncounterDef", {}).items():
        active, queue, eerrors = encounter_row_errors(
            rec_id, row, lambda eid: loaded_enemies[eid][1] if eid in loaded_enemies else None)
        for field, message in eerrors:
            errors.append(f"{dom}/EncounterDef/{rec_id}.{field}: {message}")
        for field, ids in (("enemyIds", active), ("queueEnemyIds", queue)):
            for i, target in enumerate(ids or []):
                check_ref(dom, "EncounterDef", rec_id, f"{field}[{i}]", target, "Enemy")

    # RD-18 §6.16 (IMP-043B D-01·D-02·D-03·FIX-05): 공식 EventDef 8종·MapSlotTemplate 45칸 — C# RunEventDataSchema와 같은 선언 구조·정확값 판정과
    # 선택지 참조(PoolDef·Curse CardDef·ENC.F{floor}.N3를 적격 층으로 펼친 EncounterDef)·칸 encounterId 참조 3상태(발생 횟수 단위).
    for rec_id, (dom, row) in table_rows.get("EventDef", {}).items():
        refs, eerrors = event_row_errors(rec_id, row)
        for field, message in eerrors:
            errors.append(f"{dom}/EventDef/{rec_id}.{field}: {message}")
        for field, target, kind in refs:
            check_ref(dom, "EventDef", rec_id, field, target, kind)
        if isinstance(row.get("nodeBuffPoolId"), str) and row["nodeBuffPoolId"]:
            check_ref(dom, "EventDef", rec_id, "nodeBuffPoolId", row["nodeBuffPoolId"], "Pool")
    for rec_id, (dom, row) in table_rows.get("MapSlotTemplate", {}).items():
        for field, message in map_slot_row_errors(rec_id, row):
            errors.append(f"{dom}/MapSlotTemplate/{rec_id}.{field}: {message}")
        if isinstance(row.get("encounterId"), str) and row["encounterId"]:
            check_ref(dom, "MapSlotTemplate", rec_id, "encounterId", row["encounterId"], "Encounter")

    # EffectDef 검증
    effects = table_rows.get("EffectDef", {})
    for rec_id, (dom, row) in effects.items():
        kind = row.get("kind")
        if kind not in APPROVED_EFFECT_KINDS and kind != "Composite":
            errors.append(f"{dom}/EffectDef/{rec_id}.kind: 승인되지 않은 kind '{kind}'.")
        # RD-18 §6.7 (IMP-040C FIX-01·03·05): 공식 BEA 몬스터 특성 형태와 공유 키 (복합 효과 포함)
        for field, message in bea_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.9 (IMP-040D FIX-01·02·04·06·D-3): 공식 HOL 몬스터 특성 16종 고정 검증 및 부활 이벤트 트리거 HOL 소유 제한
        for field, message in hol_monster_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.11 (IMP-040E D-1~D-3·FIX-02): 공식 공용 몬스터 특성 4종 고정 검증 및 공용 전용 대상 범위 차용 금지
        for field, message in common_monster_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.12 (IMP-041A D-1·D-3·FIX-06·07): 공식 적 효과 6종 고정 검증, 적 전용 어휘·floorEffectId 차용 금지
        for field, message in enemy_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.13 (IMP-041B FIX-05): 공식 보스 효과 2종 고정 검증 및 B5 전용 어휘 3종 소유권 제한
        for field, message in boss_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.12 (IMP-041A D-3): 적 효과의 성전 압박 연결 (FloorEffectDef 참조, 미적재면 TrackedPendingExternal)
        if "floorEffectId" in row:
            if not isinstance(row["floorEffectId"], str) or not row["floorEffectId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.floorEffectId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "floorEffectId", row["floorEffectId"], "FloorEffect")
        # RD-18 §6.8 (IMP-039D FIX-01~04): 공식 HOL 효과 16종 고정 검증 (단일·복합 포함)
        for field, message in hol_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # RD-18 §6.10 (IMP-039E FIX-04·08·D-1~3): 공식 공용·저주 효과 21종 고정 검증 (단일·복합 포함)
        for field, message in common_effect_contract_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        # DR-03 (IMP-093): 함정 효과 10종과 함정 전용 대상
        for field, message in traps.trap_effect_errors(rec_id, row):
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        if kind == "Composite" or "branches" in row or rec_id in OFFICIAL_BEA_SHAPES or rec_id in OFFICIAL_MONSTER_FAMILIES:
            for field, message in validate_composite(row):
                errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
            if kind == "Composite":
                if dom == "relics.xlsx":
                    errors.append(f"{dom}/EffectDef/{rec_id}.kind: 유물은 복합 효과를 사용할 수 없습니다.")
                for field, target, target_kind in composite_refs(row):
                    check_ref(dom, "EffectDef", rec_id, field, target, target_kind)
                    if target_kind == "Card" and target in table_rows.get("CardDef", {}):
                        if table_rows["CardDef"][target][1].get("kind") != "Monster":
                            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: 몬스터 카드가 필요합니다.")
                continue
        validate_limit_fields(dom, "EffectDef", rec_id, row, require_success=False)
        app_mode = row.get("applicationMode", "Grant")
        if app_mode not in APPROVED_APP_MODES:
            errors.append(f"{dom}/EffectDef/{rec_id}.applicationMode: 허용되지 않은 값 '{app_mode}'.")
        if "amount" in row and (isinstance(row["amount"], bool) or not isinstance(row["amount"], int) or row["amount"] < 0):
            errors.append(f"{dom}/EffectDef/{rec_id}.amount: 0 이상 정수여야 합니다.")
        if "minFinalDamage" in row and (isinstance(row["minFinalDamage"], bool) or not isinstance(row["minFinalDamage"], int) or row["minFinalDamage"] < 1):
            errors.append(f"{dom}/EffectDef/{rec_id}.minFinalDamage: 1 이상 정수여야 합니다.")
        if "drawnCardCostReduction" in row:
            if kind != "Draw":
                errors.append(f"{dom}/EffectDef/{rec_id}.drawnCardCostReduction: Draw 효과 전용 필드입니다 (RD-18 §18(10)).")
            if isinstance(row["drawnCardCostReduction"], bool) or not isinstance(row["drawnCardCostReduction"], int) or row["drawnCardCostReduction"] < 1:
                errors.append(f"{dom}/EffectDef/{rec_id}.drawnCardCostReduction: 1 이상 정수여야 합니다.")
        has_hp_num = "hpThresholdNumerator" in row
        has_hp_den = "hpThresholdDenominator" in row
        if has_hp_num or has_hp_den:
            if not has_hp_num:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdNumerator: hpThresholdDenominator와 함께 지정해야 합니다.")
            if not has_hp_den:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdDenominator: hpThresholdNumerator와 함께 지정해야 합니다.")
            num_v = row.get("hpThresholdNumerator")
            den_v = row.get("hpThresholdDenominator")
            num_ok = has_hp_num and not isinstance(num_v, bool) and isinstance(num_v, int) and num_v >= 1
            den_ok = has_hp_den and not isinstance(den_v, bool) and isinstance(den_v, int) and den_v >= 2
            if has_hp_num and not num_ok:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdNumerator: 1 이상 정수여야 합니다.")
            if has_hp_den and not den_ok:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdDenominator: 2 이상 정수여야 합니다.")
            if num_ok and den_ok and num_v >= den_v:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdNumerator: hpThresholdDenominator보다 작아야 합니다.")
        if "overflow" in row:
            if kind != "Heal":
                errors.append(f"{dom}/EffectDef/{rec_id}.overflow: Heal 효과 전용 필드입니다 (RD-18 §18(10)).")
            if row["overflow"] != "Shield":
                errors.append(f"{dom}/EffectDef/{rec_id}.overflow: 'Shield'만 허용됩니다 (실제: {row['overflow']!r}).")
        for meta_field in ("triggerEvent", "targetScope", "sourceFilter"):
            if meta_field in row and (not isinstance(row[meta_field], str) or not row[meta_field].strip()):
                errors.append(f"{dom}/EffectDef/{rec_id}.{meta_field}: 비어 있지 않은 문자열이어야 합니다.")
        if row.get("targetScope") == "SelectedHealableAlly" and kind != "Heal":
            errors.append(f"{dom}/EffectDef/{rec_id}.targetScope: SelectedHealableAlly는 Heal 전용 대상입니다 (RD-18 §6.8).")
        if kind == "IncomingFlatReduction" and "minFinalDamage" not in row:
            errors.append(f"{dom}/EffectDef/{rec_id}.minFinalDamage: IncomingFlatReduction은 minFinalDamage >= 1 필수.")
        # RD-18 §6.3 SCHEMA-04·03: 희생 수 비례 피해와 개체당 전투 상한의 형식 (위치 규칙은 validate_monster_traits)
        if "amountPerSacrifice" in row:
            if type(row["amountPerSacrifice"]) is not int or row["amountPerSacrifice"] < 1:
                errors.append(f"{dom}/EffectDef/{rec_id}.amountPerSacrifice: 1 이상 정수여야 합니다.")
            if "amount" in row:
                errors.append(f"{dom}/EffectDef/{rec_id}.amountPerSacrifice: amount와 동시에 지정할 수 없습니다.")
            if kind != "Damage":
                errors.append(f"{dom}/EffectDef/{rec_id}.amountPerSacrifice: Damage 효과만 가질 수 있습니다.")
        if "entityCombatLimit" in row:
            if type(row["entityCombatLimit"]) is not int or row["entityCombatLimit"] < 1:
                errors.append(f"{dom}/EffectDef/{rec_id}.entityCombatLimit: 1 이상 정수여야 합니다.")
            if "limitScope" in row and row["limitScope"] != "Round":
                errors.append(f"{dom}/EffectDef/{rec_id}.limitScope: entityCombatLimit와 함께 쓰는 한도는 Round만 허용됩니다.")
            if not isinstance(row.get("successRule"), str) or not row["successRule"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.successRule: entityCombatLimit에는 successRule이 필수입니다.")
        extra = list(original_card_limit_errors(rec_id, row))
        if kind == "ExtraAttack":
            extra += list(extra_attack_errors(rec_id, row))
        for field, message in extra:
            errors.append(f"{dom}/EffectDef/{rec_id}.{field}: {message}")
        if "statusId" in row:
            if not isinstance(row["statusId"], str) or not row["statusId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.statusId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "statusId", row["statusId"], "Status")
        if "tokenId" in row:
            if kind != "CreateToken":
                errors.append(f"{dom}/EffectDef/{rec_id}.tokenId: CreateToken 전용 필드입니다.")
            elif not isinstance(row["tokenId"], str) or not row["tokenId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.tokenId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "tokenId", row["tokenId"], "Token")
        elif kind == "CreateToken":
            errors.append(f"{dom}/EffectDef/{rec_id}.tokenId: CreateToken 효과는 tokenId가 필수입니다.")
        if "curseCardId" in row:
            if not isinstance(row["curseCardId"], str) or not row["curseCardId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.curseCardId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "curseCardId", row["curseCardId"], "Card")
                if row["curseCardId"] != "CUR_001":
                    errors.append(f"{dom}/EffectDef/{rec_id}.curseCardId: 전투 생성 저주는 CUR_001만 허용됩니다.")
                curse_card_kind_error(dom, "EffectDef", rec_id, row["curseCardId"])

        # PM-CHECK-03 공식 유물 16종 EffectDef 의미 검증
        if rec_id in OFFICIAL_RELIC_SPECS_BY_EFFECT:
            _, sp = OFFICIAL_RELIC_SPECS_BY_EFFECT[rec_id]
            _, _, _, exp_kind, exp_mode, exp_amt, exp_trig, exp_tgt, exp_src, _, _, _, _, exp_st, exp_cur, exp_mfd, exp_dcr, exp_hpn, exp_hpd, exp_ovf = sp
            if kind != exp_kind:
                errors.append(f"{dom}/EffectDef/{rec_id}.kind: 기대 '{exp_kind}', 실제 '{kind}'.")
            if app_mode != exp_mode:
                errors.append(f"{dom}/EffectDef/{rec_id}.applicationMode: 기대 '{exp_mode}', 실제 '{app_mode}'.")
            if row.get("amount") != exp_amt:
                errors.append(f"{dom}/EffectDef/{rec_id}.amount: 기대 {exp_amt}, 실제 {row.get('amount')!r}.")
            if row.get("triggerEvent") != exp_trig:
                errors.append(f"{dom}/EffectDef/{rec_id}.triggerEvent: 기대 '{exp_trig}', 실제 {row.get('triggerEvent')!r}.")
            if row.get("targetScope") != exp_tgt:
                errors.append(f"{dom}/EffectDef/{rec_id}.targetScope: 기대 '{exp_tgt}', 실제 {row.get('targetScope')!r}.")
            if row.get("sourceFilter") != exp_src:
                errors.append(f"{dom}/EffectDef/{rec_id}.sourceFilter: 기대 '{exp_src}', 실제 {row.get('sourceFilter')!r}.")
            if exp_st is not None and row.get("statusId") != exp_st:
                errors.append(f"{dom}/EffectDef/{rec_id}.statusId: 기대 '{exp_st}', 실제 {row.get('statusId')!r}.")
            if exp_cur is not None and row.get("curseCardId") != exp_cur:
                errors.append(f"{dom}/EffectDef/{rec_id}.curseCardId: 기대 '{exp_cur}', 실제 {row.get('curseCardId')!r}.")
            if exp_mfd is not None and row.get("minFinalDamage") != exp_mfd:
                errors.append(f"{dom}/EffectDef/{rec_id}.minFinalDamage: 기대 {exp_mfd}, 실제 {row.get('minFinalDamage')!r}.")
            if exp_dcr is not None and row.get("drawnCardCostReduction") != exp_dcr:
                errors.append(f"{dom}/EffectDef/{rec_id}.drawnCardCostReduction: 기대 {exp_dcr}, 실제 {row.get('drawnCardCostReduction')!r}.")
            if exp_hpn is not None and row.get("hpThresholdNumerator") != exp_hpn:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdNumerator: 기대 {exp_hpn}, 실제 {row.get('hpThresholdNumerator')!r}.")
            if exp_hpd is not None and row.get("hpThresholdDenominator") != exp_hpd:
                errors.append(f"{dom}/EffectDef/{rec_id}.hpThresholdDenominator: 기대 {exp_hpd}, 실제 {row.get('hpThresholdDenominator')!r}.")
            if exp_ovf is not None and row.get("overflow") != exp_ovf:
                errors.append(f"{dom}/EffectDef/{rec_id}.overflow: 기대 '{exp_ovf}', 실제 {row.get('overflow')!r}.")

    # RelicDef 검증
    for rec_id, (dom, row) in table_rows.get("RelicDef", {}).items():
        kind = row.get("kind")
        if kind not in ("Normal", "Boss", "Starter"):
            errors.append(f"{dom}/RelicDef/{rec_id}.kind: Normal, Boss 또는 Starter여야 합니다.")
        for bad_alias in UNAPPROVED_TARGET_ALIASES:
            if bad_alias in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.{bad_alias}: 승인되지 않은 대상 별칭 필드 (FIX-05).")
        if "effectIds" in row:
            errors.append(f"{dom}/RelicDef/{rec_id}.effectIds: CardDef 전용 필드입니다.")
        pool_id = row.get("poolId")
        if kind == "Starter":
            if "poolId" in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.poolId: 시작 유물(kind=Starter)에는 poolId를 둘 수 없습니다 (PD-REV-01 A).")
        elif not isinstance(pool_id, str) or not pool_id.strip():
            errors.append(f"{dom}/RelicDef/{rec_id}.poolId: 필수입니다.")
        else:
            check_ref(dom, "RelicDef", rec_id, "poolId", pool_id, "Pool")
            if kind == "Normal" and pool_id != "POOL.RELIC.NORMAL":
                errors.append(f"{dom}/RelicDef/{rec_id}.poolId: 일반 유물은 POOL.RELIC.NORMAL이어야 합니다.")
            if kind == "Boss" and pool_id != "POOL.RELIC.BOSS":
                errors.append(f"{dom}/RelicDef/{rec_id}.poolId: 보스 유물은 POOL.RELIC.BOSS여야 합니다.")
        eff_id = row.get("effectId")
        if not isinstance(eff_id, str) or not eff_id.strip():
            errors.append(f"{dom}/RelicDef/{rec_id}.effectId: 필수입니다.")
        elif eff_id in APPROVED_HANDLERS:
            errors.append(f"{dom}/RelicDef/{rec_id}.effectId: 유물은 특수 HandlerId '{eff_id}'를 호출할 수 없습니다.")
        else:
            check_ref(dom, "RelicDef", rec_id, "effectId", eff_id, "Effect")

        validate_limit_fields(dom, "RelicDef", rec_id, row, require_success=True)

        parsed_floors = None
        if kind == "Starter":
            if "eligibleFloors" in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.eligibleFloors: 시작 유물(kind=Starter)에는 eligibleFloors를 둘 수 없습니다 (PD-REV-01 A).")
        elif kind == "Boss":
            if "eligibleFloors" not in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.eligibleFloors: 보스 유물은 eligibleFloors(1~4층) 필수.")
            else:
                parsed_floors = validate_eligible_floors(dom, rec_id, row["eligibleFloors"], 1, 4)
        elif "eligibleFloors" in row:
            parsed_floors = validate_eligible_floors(dom, rec_id, row["eligibleFloors"], 1, 5)

        if isinstance(eff_id, str) and eff_id in effects:
            if effects[eff_id][1].get("kind") == "Composite":
                errors.append(f"{dom}/RelicDef/{rec_id}.effectId: 유물은 복합 효과를 사용할 수 없습니다.")
            if effects[eff_id][1].get("kind") == "ShopRefreshFree" and row.get("limitScope") != "Visit":
                errors.append(f"{dom}/RelicDef/{rec_id}.limitScope: ShopRefreshFree 유물은 Visit 한도 필수.")

        # PM-CHECK-03 공식 유물 16종 RelicDef 의미 검증
        if rec_id in OFFICIAL_RELIC_SPECS:
            exp_rkind, exp_pool, exp_eff, _, _, _, _, _, _, exp_lscope, exp_lcnt, exp_srule, exp_floors, _, _, _, _, _, _, _ = OFFICIAL_RELIC_SPECS[rec_id]
            if kind != exp_rkind:
                errors.append(f"{dom}/RelicDef/{rec_id}.kind: 기대 '{exp_rkind}', 실제 '{kind}'.")
            if exp_pool is not None and pool_id != exp_pool:
                errors.append(f"{dom}/RelicDef/{rec_id}.poolId: 기대 '{exp_pool}', 실제 '{pool_id}'.")
            if eff_id != exp_eff:
                errors.append(f"{dom}/RelicDef/{rec_id}.effectId: 1:1 기대 '{exp_eff}', 실제 '{eff_id}'.")
            if row.get("limitScope") != exp_lscope:
                errors.append(f"{dom}/RelicDef/{rec_id}.limitScope: 기대 '{exp_lscope}', 실제 {row.get('limitScope')!r}.")
            if row.get("limitCount") != exp_lcnt:
                errors.append(f"{dom}/RelicDef/{rec_id}.limitCount: 기대 {exp_lcnt}, 실제 {row.get('limitCount')!r}.")
            if row.get("successRule") != exp_srule:
                errors.append(f"{dom}/RelicDef/{rec_id}.successRule: 기대 '{exp_srule}', 실제 {row.get('successRule')!r}.")
            if exp_floors is not None and parsed_floors is not None and parsed_floors != exp_floors:
                errors.append(f"{dom}/RelicDef/{rec_id}.eligibleFloors: 기대 {exp_floors}, 실제 {parsed_floors}.")

    # CardDef 참조 검증 (RD-18 §16.2). classId·effectId는 동일 도메인, monsterId는 등록된 타 도메인 보류.
    # RD-18 §6.10 (IMP-039E PM-FIX-01): staging은 공식 도메인 문맥이다. RD15_C_G*·CUR_* 카드 행은 cards-common.xlsx 소유
    # 공식 카드이므로, 공식 효과의 적재 여부와 무관하게 공식 카드 28종 고정과 Curse effectId 필수를 적용한다.
    for rec_id, (dom, row) in table_rows.get("CardDef", {}).items():
        for field, message in hol_card_contract_errors(rec_id, row):
            errors.append(f"{dom}/CardDef/{rec_id}.{field}: {message}")
        for field, message in card_kind_contract_errors(row, official_context=True):
            errors.append(f"{dom}/CardDef/{rec_id}.{field}: {message}")
        for field, message in common_card_contract_errors(rec_id, row):
            errors.append(f"{dom}/CardDef/{rec_id}.{field}: {message}")
        # DR-01·DR-02·DR-04 (IMP-093): 지연 발동 키워드와 공식 함정 카드 10장
        for field, message in traps.trap_card_errors(rec_id, row):
            errors.append(f"{dom}/CardDef/{rec_id}.{field}: {message}")
        if "classId" in row:
            class_id = row.get("classId")
            if not isinstance(class_id, str) or not class_id.strip():
                errors.append(f"{dom}/CardDef/{rec_id}.classId: 비어 있지 않은 문자열이어야 합니다.")
            elif class_id in ("COM", "CUR"):
                pass
            elif class_id == "CLASS.NEU":
                errors.append(f"{dom}/CardDef/{rec_id}.classId: CLASS.NEU는 MVP 플레이 제외입니다.")
            elif class_id.startswith("CLASS."):
                check_ref(dom, "CardDef", rec_id, "classId", class_id, "Class")
            else:
                errors.append(f"{dom}/CardDef/{rec_id}.classId: CLASS.* / COM / CUR 형식이어야 합니다.")
        monster_id = row.get("monsterId")
        if isinstance(monster_id, str) and monster_id.strip():
            check_ref(dom, "CardDef", rec_id, "monsterId", monster_id, "AllyMonster")
        effect_id = row.get("effectId")
        if isinstance(effect_id, str) and effect_id.strip() and effect_id not in APPROVED_HANDLERS:
            check_ref(dom, "CardDef", rec_id, "effectId", effect_id, "Effect")
        effect_ids = row.get("effectIds")
        if isinstance(effect_ids, list):
            for i, item in enumerate(effect_ids):
                if isinstance(item, str) and item.strip() and item not in APPROVED_HANDLERS:
                    check_ref(dom, "CardDef", rec_id, f"effectIds[{i}]", item, "Effect")
        pool_id = row.get("poolId")
        if isinstance(pool_id, str) and pool_id.strip():
            check_ref(dom, "CardDef", rec_id, "poolId", pool_id, "Pool")

    # PoolDef 검증
    pool_entry_kinds = {"Card": "Card", "Relic": "Relic", "NodeBuff": "NodeBuff", "Event": "Event", "Enemy": "Enemy"}
    for rec_id, (dom, row) in table_rows.get("PoolDef", {}).items():
        if "eligibleFloors" in row:
            errors.append(f"{dom}/PoolDef/{rec_id}.eligibleFloors: 금지 필드 (eligibleFloors는 RelicDef 단일 소유).")
        pkind = row.get("kind")
        if pkind not in pool_entry_kinds:
            errors.append(f"{dom}/PoolDef/{rec_id}.kind: 허용되지 않은 PoolDef.kind '{pkind}'.")
            continue
        entries = row.get("entries")
        if not isinstance(entries, list) or len(entries) == 0:
            errors.append(f"{dom}/PoolDef/{rec_id}.entries: 비어 있지 않은 문자열 배열 필수.")
            continue
        seen_e: set[str] = set()
        for i, entry in enumerate(entries):
            if not isinstance(entry, str) or not entry.strip():
                errors.append(f"{dom}/PoolDef/{rec_id}.entries[{i}]: 비어 있지 않은 문자열 필수.")
                continue
            if entry in seen_e:
                errors.append(f"{dom}/PoolDef/{rec_id}.entries[{i}]: 중복 항목 '{entry}'.")
                continue
            seen_e.add(entry)
            check_ref(dom, "PoolDef", rec_id, f"entries[{i}]", entry, pool_entry_kinds[pkind])
            if pkind == "Relic":
                loaded_relic = table_rows.get("RelicDef", {}).get(entry)
                if entry.startswith("RD17-S") or (loaded_relic is not None and loaded_relic[1].get("kind") == "Starter"):
                    errors.append(f"{dom}/PoolDef/{rec_id}.entries[{i}]: 시작 유물 '{entry}'는 유물 획득 풀({rec_id})에 넣을 수 없습니다 (PD-REV-01 A, RD-18 §12).")
            loaded_card = table_rows.get("CardDef", {}).get(entry) if pkind == "Card" else None
            if pkind == "Card" and (entry.startswith("CUR_") or (loaded_card is not None and loaded_card[1].get("kind") == "Curse")):
                errors.append(f"{dom}/PoolDef/{rec_id}.entries[{i}]: 저주 카드 '{entry}'는 카드 풀에 넣을 수 없습니다 (RD-12, RD-15 R4-C, FIX-03).")

        if rec_id == "POOL.RELIC.NORMAL":
            exp_norm = sorted(k for k, v in OFFICIAL_RELIC_SPECS.items() if v[0] == "Normal")
            if sorted(seen_e) != exp_norm:
                errors.append(f"{dom}/PoolDef/{rec_id}.entries: 공식 일반 유물 8종 불일치 (실제: {sorted(seen_e)}).")
        elif rec_id == "POOL.COMMON":
            if sorted(seen_e) != sorted(OFFICIAL_COMMON_POOL) or len(entries) != len(OFFICIAL_COMMON_POOL):
                errors.append(f"{dom}/PoolDef/{rec_id}.entries: 공식 공통 획득 카드 27종과 일치해야 합니다 (RD-12, RD-15 R4-A·R4-B, FIX-03, DR-04).")
        elif rec_id == "POOL.RELIC.BOSS":
            exp_boss = sorted(k for k, v in OFFICIAL_RELIC_SPECS.items() if v[0] == "Boss")
            if sorted(seen_e) != exp_boss:
                errors.append(f"{dom}/PoolDef/{rec_id}.entries: 공식 보스 유물 4종 불일치 (실제: {sorted(seen_e)}).")

    # RD-18 §6·§7·§11·§16.2 (FIX-QA-05 #379, IMP-042 PM-CHECK-01 이행): 상태이상·층 효과·노드 버프 행.
    # C# CatalogStagingValidator.ValidateStagingStatusBuffRows와 같은 판정이며 참조는 check_ref 3상태를 그대로 쓴다.
    validate_status_buff_rows(table_rows, errors, check_ref)
    validate_card_permissions(table_rows, errors)
    # RD-18 §16.2 (IMP-040B): 융합 레시피 행 — 재료·결과 참조, 재료 A≠B, 재료는 융합 결과가 아니고 결과는 Fusion
    loaded_monsters = table_rows.get("AllyMonsterDef", {})

    def monster_kind(monster_id: str):
        return loaded_monsters[monster_id][1].get("kind") if monster_id in loaded_monsters else None

    for rec_id, (dom, row) in table_rows.get("FusionRecipeDef", {}).items():
        for field in ("materialAId", "materialBId", "resultMonsterId"):
            target = row.get(field)
            if not isinstance(target, str) or not target.strip():
                errors.append(f"{dom}/FusionRecipeDef/{rec_id}.{field}: 필수 문자열 필드입니다.")
            else:
                check_ref(dom, "FusionRecipeDef", rec_id, field, target, "AllyMonster")
        result_kind = monster_kind(row["resultMonsterId"]) if isinstance(row.get("resultMonsterId"), str) else None
        if result_kind is not None and result_kind != "Fusion":
            errors.append(f"{dom}/FusionRecipeDef/{rec_id}.resultMonsterId: 융합 결과는 Fusion 종류의 AllyMonsterDef여야 합니다 (실제: {result_kind}).")
        for field, message in fusion_recipe_relation_errors(row, monster_kind):
            errors.append(f"{dom}/FusionRecipeDef/{rec_id}.{field}: {message}")

    # RD-18 §5·§6.7·§16.2 (IMP-040C): 진화 경로 행 — 출발·결과 참조, 단일 결과(toMonsterId·weight)와 outcomes 배타, 단계 정보, 공식 경로 결합
    for rec_id, (dom, row) in table_rows.get("EvolutionPathDef", {}).items():
        if row.get("kind") != "Evolution":
            errors.append(f"{dom}/EvolutionPathDef/{rec_id}.kind: EvolutionPathDef.kind는 Evolution이어야 합니다 (RD-18 §5).")
        fields = ("fromMonsterId",) if "outcomes" in row else ("fromMonsterId", "toMonsterId")
        for field in fields:
            target = row.get(field)
            if not isinstance(target, str) or not target.strip():
                errors.append(f"{dom}/EvolutionPathDef/{rec_id}.{field}: 필수 문자열 필드입니다.")
            else:
                check_ref(dom, "EvolutionPathDef", rec_id, field, target, "AllyMonster")
        if "outcomes" not in row and (type(row.get("weight")) is not int or not 1 <= row["weight"] <= 2147483647):
            errors.append(f"{dom}/EvolutionPathDef/{rec_id}.weight: 1 이상 정수가 필요합니다.")
        refs, path_errors = evolution_path_row_errors(rec_id, row, monster_kind)
        for field, message in path_errors:
            errors.append(f"{dom}/EvolutionPathDef/{rec_id}.{field}: {message}")
        for field, target in refs:
            check_ref(dom, "EvolutionPathDef", rec_id, field, target, "AllyMonster")

    validate_skill_composite_references(table_rows, errors)
    validate_common_effect_references(table_rows, errors)
    traps.validate_trap_references(table_rows, ALL_EFFECT_REFERENCE_TABLES, errors)
    validate_card_pool_permissions(table_rows, errors)
    validate_monster_traits(table_rows, errors, seen_domains)
    # RD-18 §5 D1 (IMP-040B): 원소 변환 형태 카드의 몬스터 원소 = 시작 스킬 분기 원소 (카드·몬스터가 적재된 경우)
    validate_element_forms(table_rows, errors)
    # RD-18 §6.7 (IMP-040C FIX-03·06): 진화 경로 간 관계·Evolution 몬스터 카드 금지·활성화 경로·공유 키 결합
    validate_evolution_relations(table_rows, errors)

    # RD-18 §6.12 (IMP-041A D-1) · §6.13 (IMP-041B FIX-06): 적/보스 전용 필드 위치 및 효과 참조 소유권
    for table, rows in table_rows.items():
        for rec_id, (dom, row) in rows.items():
            for field, message in enemy_field_placement_errors(table, row):
                errors.append(f"{dom}/{table}/{rec_id}.{field}: {message}")
            for field, message in boss_field_placement_errors(table, row):
                errors.append(f"{dom}/{table}/{rec_id}.{field}: {message}")
            if table in ALL_EFFECT_REFERENCE_TABLES:
                for field, message in enemy_effect_reference_errors(table, row):
                    errors.append(f"{dom}/{table}/{rec_id}.{field}: {message}")
                for field, message in boss_effect_reference_errors(table, row):
                    errors.append(f"{dom}/{table}/{rec_id}.{field}: {message}")
    # RD-18 §6.12 (IMP-041A FIX-06): 소유 도메인 enemies.xlsx가 적재되면 공식 20종·효과 6종이 모두 있어야 한다.
    if ENEMY_DOMAIN in seen_domains:
        for rid in OFFICIAL_ENEMIES:
            if rid not in table_rows.get("EnemyDef", {}):
                errors.append(f"{ENEMY_DOMAIN}/EnemyDef/{rid}.id: 적재된 적 도메인({ENEMY_DOMAIN})에 공식 일반·정예 적 '{rid}'가 없습니다 "
                              "(RD-18 §6.12 FIX-06).")
        for eid in OFFICIAL_ENEMY_EFFECTS:
            if eid not in table_rows.get("EffectDef", {}):
                errors.append(f"{ENEMY_DOMAIN}/EffectDef/{eid}.id: 적재된 적 도메인({ENEMY_DOMAIN})에 공식 적 효과 '{eid}'가 없습니다 "
                              "(RD-18 §6.12 FIX-06).")
    # RD-18 §6.13 (IMP-041B FIX-01): 소유 도메인 bosses.xlsx가 적재되면 공식 보스 5종·패턴 5종·효과 2종이 모두 있어야 한다.
    if BOSS_DOMAIN in seen_domains:
        for rid in OFFICIAL_BOSS_ENEMIES:
            if rid not in table_rows.get("EnemyDef", {}):
                errors.append(f"{BOSS_DOMAIN}/EnemyDef/{rid}.id: 적재된 보스 도메인({BOSS_DOMAIN})에 공식 보스 '{rid}'가 없습니다 (RD-18 §6.13 FIX-01).")
        for pid in OFFICIAL_BOSS_PATTERNS:
            if pid not in table_rows.get("BossPatternDef", {}):
                errors.append(f"{BOSS_DOMAIN}/BossPatternDef/{pid}.id: 적재된 보스 도메인({BOSS_DOMAIN})에 공식 보스 패턴 '{pid}'가 없습니다 (RD-18 §6.13 FIX-01).")
        for eid in OFFICIAL_BOSS_EFFECTS:
            if eid not in table_rows.get("EffectDef", {}):
                errors.append(f"{BOSS_DOMAIN}/EffectDef/{eid}.id: 적재된 보스 도메인({BOSS_DOMAIN})에 공식 보스 효과 '{eid}'가 없습니다 (RD-18 §6.13 FIX-05).")

    # RD-18 §6.14 (IMP-041C FIX-05): 소유 도메인 encounters.xlsx가 적재되면 공식 인카운터 25종이 모두 있어야 한다 (미적재 staging은 강제하지 않는다).
    if ENCOUNTER_DOMAIN in seen_domains:
        for rid in OFFICIAL_ENCOUNTERS:
            if rid not in table_rows.get("EncounterDef", {}):
                errors.append(f"{ENCOUNTER_DOMAIN}/EncounterDef/{rid}.id: 적재된 인카운터 도메인({ENCOUNTER_DOMAIN})에 {ENC_EXACT_TAG} '{rid}'가 없습니다 "
                              "(RD-18 §6.14 FIX-05).")
        # F89 / FIX-10A (IMP-041C FIX-02·PM-06): 배치 원본이 적재되면 C# ValidateAllAoEPlacementCrossCheck와 같은 실제 배치 층 교차 검증.
        # 미적재 부분 staging은 기존 PendingExternal 계약을 유지한다.
        for table, rec_id, field, message in all_aoe_placement_errors(table_rows):
            dom = table_rows[table][rec_id][0]
            errors.append(f"{dom}/{table}/{rec_id}.{field}: {message}")

    # RD-18 §6.16 (IMP-043B FIX-05): 소유 도메인 run-events.xlsx가 적재되면 공식 이벤트 8종(층별 6종·가중치 합 100)과 칸 템플릿 45칸이 모두 있어야 한다.
    if RUN_EVENT_DOMAIN in seen_domains:
        loaded_events = {rid: row for rid, (_, row) in table_rows.get("EventDef", {}).items()}
        for rid, field, message in official_event_presence_errors(loaded_events):
            errors.append(f"{RUN_EVENT_DOMAIN}/EventDef/{rid}.{field}: {message}")
        for sid in OFFICIAL_SLOTS:
            if sid not in table_rows.get("MapSlotTemplate", {}):
                errors.append(f"{RUN_EVENT_DOMAIN}/MapSlotTemplate/{sid}.id: {RUN_EVENT_EXACT_TAG} 칸 템플릿 '{sid}'가 없습니다 (45칸, RD-18 §6.16).")

    # RD-18 §16.2·§6.11 (IMP-040E FIX-06·08): TrackedPendingExternal은 미적재 도메인 소유 참조만이다.
    # 소유 도메인이 함께 적재됐는데 대상 행이 없으면 InvalidReference다 (공식 행 삭제·ID 변조 우회 차단).
    kept = []
    for p in pending_externals:
        if p["owner_domain"] in seen_domains:
            errors.append(f"{p['source_domain']}/{p['source_table']}/{p['source_id']}.{p['field']}: "
                          f"소유 도메인 '{p['owner_domain']}'이 적재되었으나 참조 대상 '{p['target_id']}'({p['expected_kind']})이 없습니다 "
                          "(InvalidReference, RD-18 §16.2).")
        else:
            kept.append(p)
    pending_externals = kept

    return {
        "ok": len(errors) == 0,
        "is_full_official_catalog": False,
        "note": "도메인 staging 검증 결과입니다. 16종 전체 OfficialCatalog 검증(IMP-044)을 대체하지 않습니다.",
        "table_counts": {k: len(v) for k, v in sorted(table_rows.items())},
        "errors": errors,
        "pending_external_references": pending_externals,
        "resolved_internal_references": resolved_internal,
    }



def non_empty_str(value) -> bool:
    return isinstance(value, str) and bool(value.strip())


def validate_status_buff_rows(table_rows: dict, errors: list[str], check_ref) -> None:
    """RD-18 §6·§7·§11 (FIX-QA-05 #379): StatusDef·FloorEffectDef·NodeBuffDef 행 판정 (C01~C17).

    필수 kind·id·displayName·소유권·중복은 첫 패스가 보고하므로 여기서는 그 뒤의 필드 규칙만 본다.
    """
    for rec_id, (dom, row) in table_rows.get("StatusDef", {}).items():
        kind = row.get("kind")
        if not non_empty_str(kind):
            continue
        if kind not in APPROVED_STATUS_KINDS:
            errors.append(f"{dom}/StatusDef/{rec_id}.kind: 승인되지 않은 상태 kind '{kind}' (RD-18 §6 승인 8종).")
        if "maxStacks" in row:
            max_stacks = row["maxStacks"]
            if not positive_int(max_stacks):
                errors.append(f"{dom}/StatusDef/{rec_id}.maxStacks: 1 이상 정수여야 합니다 (실제 {max_stacks!r}).")
            elif kind in STATUS_FIXED_MAX_STACKS and max_stacks != STATUS_FIXED_MAX_STACKS[kind]:
                errors.append(f"{dom}/StatusDef/{rec_id}.maxStacks: {kind} 최대 스택은 {STATUS_FIXED_MAX_STACKS[kind]}이어야 합니다 "
                              f"(실제 {max_stacks}, RD-18 §11).")

    for rec_id, (dom, row) in table_rows.get("FloorEffectDef", {}).items():
        kind = row.get("kind")
        if non_empty_str(kind) and kind not in FLOOR_EFFECT_KINDS:
            errors.append(f"{dom}/FloorEffectDef/{rec_id}.kind: 허용되지 않은 FloorEffectDef.kind '{kind}'.")
        if "floor" not in row:
            errors.append(f"{dom}/FloorEffectDef/{rec_id}.floor: 필수입니다.")
        elif not positive_int(row["floor"]) or row["floor"] > FLOOR_COUNT:
            errors.append(f"{dom}/FloorEffectDef/{rec_id}.floor: 1~{FLOOR_COUNT} 정수여야 합니다 (실제 {row['floor']!r}, RD-18 §5).")
        if "effectId" in row:
            eff_id = row["effectId"]
            if not non_empty_str(eff_id):
                errors.append(f"{dom}/FloorEffectDef/{rec_id}.effectId: 비어 있지 않은 문자열이어야 합니다.")
            elif eff_id not in APPROVED_HANDLERS:
                check_ref(dom, "FloorEffectDef", rec_id, "effectId", eff_id, "Effect")

    effects = table_rows.get("EffectDef", {})
    for rec_id, (dom, row) in table_rows.get("NodeBuffDef", {}).items():
        kind = row.get("kind")
        if non_empty_str(kind) and kind not in NODE_BUFF_KINDS:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.kind: NodeBuff여야 합니다 (실제 '{kind}').")
        for field in NODE_BUFF_FORBIDDEN_FIELDS:
            if field in row:
                errors.append(f"{dom}/NodeBuffDef/{rec_id}.{field}: 노드 버프 행의 금지 필드입니다 (RD-18 §11·FIX-10D).")
        value = row.get("value")
        value_ok = positive_int(value)
        if "value" not in row:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.value: 필수입니다.")
        elif not value_ok:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.value: 1 이상 정수여야 합니다 (실제 {value!r}, RD-18 §11).")
        pool_id = row.get("poolId")
        if "poolId" not in row:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.poolId: 필수입니다.")
        elif not non_empty_str(pool_id):
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.poolId: 비어 있지 않은 문자열이어야 합니다.")
        else:
            check_ref(dom, "NodeBuffDef", rec_id, "poolId", pool_id, "Pool")
            if pool_id != NODE_BUFF_POOL_ID:
                errors.append(f"{dom}/NodeBuffDef/{rec_id}.poolId: 노드 버프 풀은 '{NODE_BUFF_POOL_ID}'여야 합니다 (RD-18 §7).")
        eff_id = row.get("effectId")
        if "effectId" not in row:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.effectId: 필수입니다.")
        elif not non_empty_str(eff_id):
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.effectId: 비어 있지 않은 문자열이어야 합니다.")
        elif eff_id in APPROVED_HANDLERS:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.effectId: 노드 버프는 특수 HandlerId '{eff_id}'를 호출할 수 없습니다 (RD-18 §6·§11).")
        else:
            check_ref(dom, "NodeBuffDef", rec_id, "effectId", eff_id, "Effect")

        # PMD-A14-2·PM-01·PM-02: 공식 3종은 효과 ID·효과 kind·수치가 RD-18 §6.17·§7과 정확히 같아야 한다.
        spec = OFFICIAL_NODE_BUFF_EFFECTS.get(rec_id)
        if spec is None:
            continue
        exp_eid, exp_kind, exp_value = spec
        if non_empty_str(eff_id) and eff_id != exp_eid:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.effectId: 공식 노드 버프는 '{exp_eid}'를 참조해야 합니다 (실제 '{eff_id}', RD-18 §6.17).")
        if value_ok and value != exp_value:
            errors.append(f"{dom}/NodeBuffDef/{rec_id}.value: 공식 수치는 {exp_value}입니다 (실제 {value}, RD-18 §7).")
        if eff_id != exp_eid or exp_eid not in effects:
            continue
        eff_dom, eff_row = effects[exp_eid]
        eff_kind = eff_row.get("kind")
        if non_empty_str(eff_kind) and eff_kind != exp_kind:
            errors.append(f"{eff_dom}/EffectDef/{exp_eid}.kind: 공식 노드 버프 '{rec_id}' 효과 kind는 '{exp_kind}'여야 합니다 "
                          f"(실제 '{eff_kind}', RD-18 §6.17).")
        if "amount" not in eff_row:
            errors.append(f"{eff_dom}/EffectDef/{exp_eid}.amount: 공식 노드 버프 '{rec_id}' 효과 수치 {exp_value}가 필요합니다 (RD-18 §7).")
        elif type(eff_row["amount"]) is int and eff_row["amount"] != exp_value:
            errors.append(f"{eff_dom}/EffectDef/{exp_eid}.amount: 공식 노드 버프 '{rec_id}' 효과 수치는 {exp_value}입니다 "
                          f"(실제 {eff_row['amount']}, RD-18 §7).")

CLASS_CARD_DOMAINS = {
    "cards-nec.xlsx": "CLASS.NEC", "cards-ele.xlsx": "CLASS.ELE",
    "cards-bea.xlsx": "CLASS.BEA", "cards-hol.xlsx": "CLASS.HOL",
}
# DataSchemaContentRules.AllowsHandler / ClassAbilityRules (RD-08·09). 나머지 HandlerId는 클래스 제한이 없다.
HANDLER_CLASSES = {
    "Sacrifice": ("CLASS.NEC", "CLASS.NEU"), "Fusion": ("CLASS.ELE", "CLASS.NEU"),
    "Evolution": ("CLASS.BEA", "CLASS.NEU"), "Revive": ("CLASS.HOL",),
}
CLASS_POOL_RE = re.compile(r"^POOL\.(CLASS|TOP)\.(NEC|ELE|BEA|HOL)$")


# RD-08 §4.1 ClassAbilityRules와 같은 전용 능력 권한 (PM-CHECK-01).
# RD-18 §6.4: F10 Fuse 단계는 융합(ELE·NEU) 권한이다 (FIX-05).
ABILITY_CLASSES = {
    "CombatHeal": ("CLASS.HOL", "CLASS.NEU"),
    "Evolution": ("CLASS.BEA", "CLASS.NEU"),
    "Fusion": ("CLASS.ELE", "CLASS.NEU"),
    "Revive": ("CLASS.HOL",),
}
STEP_ABILITIES = {
    "Heal": "CombatHeal",
    "ActivateEvolution": "Evolution",
    "AdvanceEvolutionProgress": "Evolution",
    "Fuse": "Fusion",
    "Revive": "Revive",
}


def effect_abilities(row: dict) -> list[str]:
    """효과가 실행하는 전용 능력. 단일 Heal과 복합 효과 단계의 Heal·ActivateEvolution (RD-08 §4.1·P03·P04)."""
    found = set()
    if row.get("kind") == "Heal":
        found.add("CombatHeal")

    def walk(node):
        if isinstance(node, dict):
            if node.get("op") in STEP_ABILITIES:
                found.add(STEP_ABILITIES[node["op"]])
            for child in node.values():
                walk(child)
        elif isinstance(node, list):
            for child in node:
                walk(child)

    if row.get("kind") == "Composite":
        walk(row.get("branches"))
    return sorted(found)


def card_effect_fields(row: dict) -> list[tuple[str, str]]:
    if isinstance(row.get("effectIds"), list):
        return [(f"effectIds[{i}]", e) for i, e in enumerate(row["effectIds"]) if isinstance(e, str)]
    if isinstance(row.get("effectId"), str):
        return [("effectId", row["effectId"])]
    return []


def uses_sacrifice_reserved_slot(effect_row: dict) -> bool:
    branches = effect_row.get("branches") if effect_row.get("kind") == "Composite" else None
    return isinstance(branches, list) and any(
        isinstance(step, dict) and step.get("slot") == "SacrificeReserved"
        for branch in branches if isinstance(branch, dict) and isinstance(branch.get("steps"), list)
        for step in branch["steps"])


def validate_card_permissions(table_rows: dict, errors: list[str]) -> None:
    """희생 위치, HandlerId·클래스 효과 권한, 희생 전용 효과의 공용 우회 금지 (RD-08 S02·R3-C, RD-15 R3-B, RD-18 §6.2)."""
    cards = table_rows.get("CardDef", {})
    effects = table_rows.get("EffectDef", {})
    sacrifice_only = {eid for eid, (_, row) in effects.items() if uses_sacrifice_reserved_slot(row)}
    for _, (_, row) in cards.items():
        refs = [e for _, e in card_effect_fields(row)]
        if refs[:1] == ["Sacrifice"]:
            sacrifice_only.update(e for e in refs[1:] if e not in APPROVED_HANDLERS
                                  and resolve_row_owner("EffectDef", e) in CLASS_CARD_DOMAINS)
    for rec_id, (dom, row) in cards.items():
        class_id = row.get("classId")
        fields = card_effect_fields(row)
        has_exhaust = row.get("exhaust") is True
        for _, effect_id in fields:
            if effect_id in EXHAUST_REQUIRED_EFFECT_IDS and not has_exhaust:
                errors.append(f"{dom}/CardDef/{rec_id}.exhaust: 효과 '{effect_id}'를 참조하는 카드는 exhaust: true가 필수입니다 (RD-18 §6.2·§6.6).")
        leads_with_sacrifice = [e for _, e in fields][:1] == ["Sacrifice"]
        sacrifices = [f for f, e in fields if e == "Sacrifice"]
        if isinstance(row.get("effectIds"), list) and sacrifices:
            if not leads_with_sacrifice or len(sacrifices) > 1 or len(fields) < 2:
                errors.append(f"{dom}/CardDef/{rec_id}.effectIds: Sacrifice는 맨 앞에 한 번만 오고 뒤에 추가 효과가 필요합니다.")
        elif row.get("effectId") == "Sacrifice" and not (
                row.get("kind") == "Monster" and isinstance(row.get("monsterId"), str) and row["monsterId"].strip()):
            errors.append(f"{dom}/CardDef/{rec_id}.effectId: 희생만 하는 카드는 허용되지 않습니다 (RD-08 S02).")
        for field, effect_id in fields:
            if effect_id in HANDLER_CLASSES:
                allowed = HANDLER_CLASSES[effect_id]
            else:
                owner = CLASS_CARD_DOMAINS.get(resolve_row_owner("EffectDef", effect_id) or "") or common_effect_card_class(effect_id)
                allowed = (owner,) if owner else None
            if allowed and class_id not in allowed:
                errors.append(f"{dom}/CardDef/{rec_id}.{field}: '{effect_id}'는 {'/'.join(allowed)} 카드만 사용할 수 있습니다.")
            if effect_id in effects:
                for ability in effect_abilities(effects[effect_id][1]):
                    if class_id not in ABILITY_CLASSES[ability]:
                        errors.append(f"{dom}/CardDef/{rec_id}.{field}: '{effect_id}'의 전용 능력 {ability}는 "
                                      f"{'/'.join(ABILITY_CLASSES[ability])} 카드만 사용할 수 있습니다 (RD-08 §4.1).")
            if effect_id in sacrifice_only and not leads_with_sacrifice:
                errors.append(f"{dom}/CardDef/{rec_id}.{field}: 희생 전용 효과 '{effect_id}'는 Sacrifice로 시작하는 카드만 사용할 수 있습니다.")
            if class_id in ("COM", "CUR"):
                for message in common_card_capability_errors(effect_id, effects.get(effect_id, (None, None))[1]):
                    errors.append(f"{dom}/CardDef/{rec_id}.{field}: {message}")


def card_kind_contract_errors(row: dict, official_context: bool):
    """RD-18 §5·§6.10 (IMP-039E FIX-02): 카드 종류 열거, kind Curse ⇔ classId CUR, monsterId는 Monster 전용, 저주 효과 참조 형식."""
    kind, class_id = row.get("kind"), row.get("classId")
    if kind not in CARD_KINDS:
        yield "kind", f"카드 종류는 Monster/Skill/Curse만 허용됩니다 (실제 {kind!r})."
    elif (kind == "Curse") != (class_id == "CUR"):
        yield "kind", "kind Curse와 classId CUR는 함께만 쓸 수 있습니다 (RD-18 §6.10 FIX-02)."
        yield "classId", "classId CUR는 kind Curse 카드 전용이고, Curse 카드의 classId는 CUR여야 합니다 (RD-18 §6.10 FIX-02)."
    if "monsterId" in row and kind != "Monster":
        yield "monsterId", "monsterId는 Monster 카드 전용 필드입니다 (RD-18 §6.10 FIX-02)."
    if row.get("echo") is True and kind != "Skill":
        yield "echo", "Echo는 Skill 카드 전용입니다 (RD07-Y02, T7-27)."
    if kind == "Curse":
        if "effectIds" in row:
            yield "effectIds", "Curse 카드는 effectIds를 쓸 수 없고 effectId 하나만 참조합니다 (RD-18 §6.10 FIX-02)."
        if row.get("effectId") in APPROVED_HANDLERS:
            yield "effectId", f"Curse 카드는 HandlerId '{row.get('effectId')}'를 쓸 수 없습니다 (RD-18 §6.10 FIX-02)."
        elif official_context and (not isinstance(row.get("effectId"), str) or not row["effectId"].strip()):
            yield "effectId", "Curse 카드는 effectId가 필수입니다 (RD-18 §6.10 FIX-02)."


def common_card_capability_errors(effect_id: str, effect_row: dict | None):
    """RD-08 G1~G4·RD-15 R4-B (IMP-039E FIX-05): COM·CUR 카드의 HandlerId, 몬스터 특성, 토큰 생성·Poison 부여 우회를 막는다."""
    if effect_id in APPROVED_HANDLERS:
        yield f"공용·저주 카드는 HandlerId '{effect_id}'를 사용할 수 없습니다 (RD-08 G1~G4, RD-18 §6.10 FIX-05)."
        return
    if is_monster_domain(resolve_row_owner("EffectDef", effect_id)):
        yield f"공용·저주 카드는 몬스터 특성 효과 '{effect_id}'를 사용할 수 없습니다 (RD-18 §6.10 FIX-05)."
    if effect_row is None:
        return
    nodes = [effect_row]
    if effect_row.get("kind") == "Composite" and isinstance(effect_row.get("branches"), list):
        nodes = [step for branch in effect_row["branches"] if isinstance(branch, dict) and isinstance(branch.get("steps"), list)
                 for step in branch["steps"] if isinstance(step, dict)]
    for node in nodes:
        op = node.get("op", node.get("kind"))
        if op == "CreateToken":
            yield f"공용·저주 카드는 '{effect_id}'의 전용 능력 토큰 생성을 사용할 수 없습니다 (RD-08 G1~G4, FIX-05)."
        elif op == "ApplyStatus" and node.get("statusId") == "STATUS_POISON":
            yield f"공용·저주 카드는 '{effect_id}'의 Poison 부여를 사용할 수 없습니다 (RD-08 G1~G4, RD-15 R4-B, FIX-05)."


def validate_common_effect_references(table_rows: dict, errors: list[str]) -> None:
    """RD-18 §6.10 FIX-05: 공용·저주 카드 효과(EFF.COM.*·EFF.CUR_*)는 7개 효과 참조 테이블 중 CardDef만 참조한다."""
    for table in ALL_EFFECT_REFERENCE_TABLES:
        if table == "CardDef":
            continue
        for rec_id, (dom, row) in table_rows.get(table, {}).items():
            refs = [("effectId", row["effectId"])] if isinstance(row.get("effectId"), str) else []
            if isinstance(row.get("effectIds"), list):
                refs += [(f"effectIds[{i}]", e) for i, e in enumerate(row["effectIds"]) if isinstance(e, str)]
            for field, eid in refs:
                if common_effect_card_class(eid):
                    errors.append(f"{dom}/{table}/{rec_id}.{field}: 공용·저주 카드 효과 '{eid}'는 카드만 참조할 수 있습니다 (RD-18 §6.10 FIX-05).")


def validate_skill_composite_references(table_rows: dict, errors: list[str]) -> None:
    """RD-18 §6.2·§6.4·§6.6 FIX-06: 스킬 전용 복합 효과(F7·F10~F13·F16·F17)는 7개 효과 참조 위치 전체에서 스킬 카드의 effectId 단독만 허용한다.
    effectIds 결합(Sacrifice·Fusion HandlerId 포함), 몬스터 카드, 아군 몬스터, 유물, 노드 버프, 층 효과, 적, 보스 패턴 참조를 거부한다."""
    effects = table_rows.get("EffectDef", {})
    skill_only = {eid for eid, (_, row) in effects.items() if skill_composite_family(row)}
    for table in ALL_EFFECT_REFERENCE_TABLES:
        for rec_id, (dom, row) in table_rows.get(table, {}).items():
            refs = [("effectId", row["effectId"])] if isinstance(row.get("effectId"), str) else []
            if isinstance(row.get("effectIds"), list):
                refs += [(f"effectIds[{i}]", e) for i, e in enumerate(row["effectIds"]) if isinstance(e, str)]
            sole_skill = table == "CardDef" and row.get("kind") == "Skill" and "effectIds" not in row
            for field, eid in refs:
                if eid in skill_only and not (sole_skill and field == "effectId"):
                    errors.append(f"{dom}/{table}/{rec_id}.{field}: 스킬 복합 효과 '{eid}'는 "
                                  "스킬 카드의 effectId 단독으로만 참조할 수 있습니다 (RD-18 §6.2·§6.4·§6.6).")


def validate_card_pool_permissions(table_rows: dict, errors: list[str]) -> None:
    """클래스·TOP·공통 카드 풀 권한 (RD12-R01, RD07-Y06 A-08). 적재된 카드만 판정하고 외부 보류는 그대로 둔다."""
    cards = table_rows.get("CardDef", {})
    pools = table_rows.get("PoolDef", {})
    def entries_of(row: dict) -> list:
        return row.get("entries") if isinstance(row.get("entries"), list) else []

    top_entries = {rec_id: {e for e in entries_of(row) if isinstance(e, str)}
                   for rec_id, (_, row) in pools.items() if rec_id.startswith("POOL.TOP.")}
    for rec_id, (dom, row) in pools.items():
        match = CLASS_POOL_RE.match(rec_id)
        if not match and rec_id != "POOL.COMMON":
            continue
        class_id = f"CLASS.{match.group(2)}" if match else "COM"
        is_top = bool(match) and match.group(1) == "TOP"
        for i, entry in enumerate(entries_of(row)):
            if not isinstance(entry, str) or entry not in cards:
                continue
            card = cards[entry][1]
            where = f"{dom}/PoolDef/{rec_id}.entries[{i}]"
            if card.get("classId") != class_id:
                errors.append(f"{where}: '{entry}'는 {class_id} 카드가 아닙니다.")
            elif is_top and card.get("kind") != "Monster":
                errors.append(f"{where}: TOP 풀은 몬스터 카드만 허용됩니다.")
            elif entry in START_DECK_CARDS and (is_top or not match or card.get("kind") != "Skill"):
                errors.append(f"{where}: 시작 덱 카드는 해당 클래스 시작 스킬만 클래스 풀에 넣을 수 있습니다.")
            elif not is_top and match and entry in top_entries.get(f"POOL.TOP.{match.group(2)}", set()):
                errors.append(f"{where}: TOP 카드는 클래스 보상 풀에 넣을 수 없습니다.")


# RD-18 §6.3 몬스터 특성 데이터 계약 (IMP-040A). C# MonsterTraitSchema와 같은 판정이다.
MONSTER_DOMAIN_CLASSES = {
    "monsters-nec.xlsx": "CLASS.NEC", "monsters-ele.xlsx": "CLASS.ELE",
    "monsters-bea.xlsx": "CLASS.BEA", "monsters-hol.xlsx": "CLASS.HOL",
    # IMP-040E FIX-03: 공용 몬스터 특성 EFF.MON.COM.*은 classId COM 아군 몬스터만 참조한다.
    "monsters-common.xlsx": "COM",
}
MONSTER_CARD_DOMAINS = {
    "monsters-nec.xlsx": "cards-nec.xlsx", "monsters-ele.xlsx": "cards-ele.xlsx",
    "monsters-bea.xlsx": "cards-bea.xlsx", "monsters-hol.xlsx": "cards-hol.xlsx",
    "monsters-common.xlsx": "cards-common.xlsx",
}


def is_monster_domain(domain: str | None) -> bool:
    return domain in MONSTER_CARD_DOMAINS


def monster_effect_fields(row: dict) -> list[tuple[str, str]]:
    if isinstance(row.get("effectIds"), list):
        return [(f"effectIds[{i}]", e) for i, e in enumerate(row["effectIds"]) if isinstance(e, str)]
    if isinstance(row.get("effectId"), str) and row["effectId"].strip():
        return [("effectId", row["effectId"])]
    return []


def has_sacrifice_range(row: dict) -> bool:
    return type(row.get("sacrificeMin")) is int and type(row.get("sacrificeMax")) is int


def linked_sacrifice_traits(row: dict) -> list[tuple[str, str]]:
    """몬스터 카드의 희생 특성 (P-3 (2)): Sacrifice로 시작하고 범위가 있으며 같은 몬스터 도메인이 소유한 후속 효과."""
    monster_id = row.get("monsterId")
    fields = card_effect_fields(row)
    if row.get("kind") != "Monster" or not isinstance(monster_id, str) or not isinstance(row.get("effectIds"), list):
        return []
    if [e for _, e in fields][:1] != ["Sacrifice"] or not has_sacrifice_range(row):
        return []
    owner = resolve_row_owner("AllyMonsterDef", monster_id)
    return [(f, e) for f, e in fields[1:]
            if owner is not None and e not in APPROVED_HANDLERS and resolve_row_owner("EffectDef", e) == owner]


def monster_trait_sources(cards: dict[str, dict], monsters: dict[str, dict]) -> dict[str, list[tuple[str, str, str, str]]]:
    """특성 보유 판정 (RD-18 §6.3 P-3). 몬스터 ID -> (테이블, 행 ID, 필드, 효과 ID) 목록. 빈 목록은 특성 없음이다."""
    sources = {mid: [("AllyMonsterDef", mid, f, e) for f, e in monster_effect_fields(row)] for mid, row in monsters.items()}
    for cid, row in cards.items():
        mid = row.get("monsterId")
        if mid in sources:
            sources[mid].extend(("CardDef", cid, f, e) for f, e in linked_sacrifice_traits(row))
    return sources


# ---------- RD-18 §5·§6.3 (IMP-040B 사용자 A안 승인): 원소·도발·추가 공격·원본 카드 전투 한도 ----------
MONSTER_ELEMENTS = ("Fire", "Water", "Wind", "Earth")
ELE_MONSTER_PREFIX = "RD15_M_ELE_"
# FIX-01: RD-15 R3-C 일반 몬스터 15종의 고유 원소. 그 밖의 공식 ELE 몬스터(시작·TOP·융합 결과)는 원소가 없다.
OFFICIAL_ELE_ELEMENTS = {
    "NM01": "Fire", "NM02": "Wind", "NM03": "Earth", "NM04": "Earth", "NM05": "Fire", "NM06": "Water", "NM07": "Wind",
    "NM08": "Fire", "NM09": "Fire", "NM10": "Fire", "NM11": "Fire", "NM12": "Fire", "NM13": "Fire", "NM14": "Earth",
    "NM15": "Wind",
}
OFFICIAL_ELE_TAUNTS = {"NM14", "FS02", "FS05"}
OFFICIAL_TRAIT_LISTS = {"RD15_M_ELE_TP03": ["EFF.MON.ELE.TP03.A", "EFF.MON.ELE.TP03.B"]}  # FIX-06
OFFICIAL_ORIGINAL_CARD_LIMITS = {"EFF.MON.ELE.TP02.A": 3, "EFF.MON.ELE.TP02.B": 3}
OFFICIAL_EXTRA_ATTACKS = {"EFF.MON.ELE.FS03": (1, 1),  # (amount, limitCount)
                          # IMP-040C FIX-05: 공식 BEA ExtraAttack 3종 (RD-15 R3-D)
                          "EFF.MON.BEA.EV04": (1, 1), "EFF.MON.BEA.TP03.B": (1, 1), "EFF.MON.BEA.EV07.B": (1, 1)}
EXTRA_ATTACK_FORBIDDEN = ("statusId", "tokenId", "amountPerSacrifice", "entityCombatLimit", "originalCardCombatLimit")


def is_int_at_least(value, low: int) -> bool:
    return type(value) is int and low <= value <= 2147483647


def extra_attack_errors(eid: str, row: dict):
    """D3: 추가 공격은 자신의 직접 공격 피해로 적을 처치했을 때 라운드당 한도 안에서 자신에게 부여한다 (FIX-02)."""
    for field, expected in (("triggerEvent", "OnKill"), ("sourceFilter", "OwnDirectAttackDamage"), ("targetScope", "Self"),
                            ("limitScope", "Round"), ("successRule", "ExtraAttackGranted")):
        if row.get(field) != expected:
            yield field, f"ExtraAttack은 {field} {expected}가 필요합니다 (RD-18 §6)."
    amount_ok = is_int_at_least(row.get("amount"), 1)
    if not amount_ok:
        yield "amount", "ExtraAttack은 1 이상 정수 amount가 필요합니다."
    count_ok = is_int_at_least(row.get("limitCount"), 1)
    if not count_ok:
        yield "limitCount", "ExtraAttack은 1 이상 정수 limitCount가 필요합니다."
    for field in EXTRA_ATTACK_FORBIDDEN:
        if field in row:
            yield field, "ExtraAttack에는 허용되지 않는 필드입니다 (RD-18 §6)."
    if eid in OFFICIAL_EXTRA_ATTACKS:
        amount, count = OFFICIAL_EXTRA_ATTACKS[eid]
        if amount_ok and row["amount"] != amount:
            yield "amount", f"공식 수치 {amount}와 다릅니다 (RD-15 R3-C)."
        if count_ok and row["limitCount"] != count:
            yield "limitCount", f"공식 수치 {count}와 다릅니다 (RD-15 R3-C)."


def original_card_limit_errors(eid: str, row: dict):
    """D5: 원본 카드 인스턴스 기준 전투 한도. 1 이상 정수, successRule 필수, entityCombatLimit와 배타, limitScope는 생략 또는 Round."""
    field = "originalCardCombatLimit"
    official = OFFICIAL_ORIGINAL_CARD_LIMITS.get(eid)
    if field not in row:
        if official is not None:
            yield field, f"공식 원본 카드 전투 한도 {official}가 필요합니다 (RD-15 R3-C)."
        return
    if not is_int_at_least(row[field], 1):
        yield field, "1 이상 정수여야 합니다."
    elif official is not None and row[field] != official:
        yield field, f"공식 수치 {official}와 다릅니다 (RD-15 R3-C)."
    if "entityCombatLimit" in row:
        yield field, "entityCombatLimit와 함께 지정할 수 없습니다 (RD-18 §6.3)."
    if "limitScope" in row and row["limitScope"] != "Round":
        yield "limitScope", "originalCardCombatLimit와 함께 쓰는 한도는 Round만 허용됩니다 (RD-18 §6.3)."
    if not isinstance(row.get("successRule"), str) or not row["successRule"].strip():
        yield "successRule", "originalCardCombatLimit에는 successRule이 필수입니다 (RD-18 §6.3)."


def monster_attribute_errors(mid: str, row: dict):
    """D1 element·D2 taunt·FIX-06 (RD-18 §5). C# MonsterTraitSchema.ValidateMonsterAttributes와 같은 판정."""
    official = mid.startswith(ELE_MONSTER_PREFIX)
    code = mid[len(ELE_MONSTER_PREFIX):] if official else None
    if "element" in row:
        element = row["element"]
        if element not in MONSTER_ELEMENTS:
            yield "element", "element는 Fire/Water/Wind/Earth 중 하나여야 합니다 (생략 = 원소 없음)."
        elif official and OFFICIAL_ELE_ELEMENTS.get(code) != element:
            expected = OFFICIAL_ELE_ELEMENTS.get(code)
            yield "element", ("이 공식 ELE 몬스터는 원소가 없습니다 (RD-15 R3-C)." if expected is None
                              else f"공식 원소는 {expected}입니다 (RD-15 R3-C).")
        if row.get("classId") != "CLASS.ELE" or row.get("kind") != "Normal":
            yield "element", "element는 CLASS.ELE 일반(Normal) 몬스터만 가질 수 있습니다 (RD-18 §5)."
    elif official and code in OFFICIAL_ELE_ELEMENTS:
        yield "element", f"공식 원소 {OFFICIAL_ELE_ELEMENTS[code]}가 필요합니다 (RD-15 R3-C)."
    if "taunt" in row:
        if row["taunt"] != "Defensive" or not isinstance(row["taunt"], str):
            yield "taunt", "taunt는 Defensive만 허용됩니다 (생략 = 도발 없음)."
        elif official and code not in OFFICIAL_ELE_TAUNTS:
            yield "taunt", "이 공식 ELE 몬스터는 도발이 없습니다 (RD-15 R3-C)."
    elif official and code in OFFICIAL_ELE_TAUNTS:
        yield "taunt", "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-C)."
    if mid in OFFICIAL_TRAIT_LISTS and row.get("effectIds") != OFFICIAL_TRAIT_LISTS[mid]:
        yield "effectIds", f"공식 특성 목록은 [{', '.join(OFFICIAL_TRAIT_LISTS[mid])}]입니다 (FIX-06)."
    # IMP-040C FIX-05·D-2: 공식 BEA 몬스터 26종의 종류·도발·특성 목록 (RD-15 R3-A·R3-D)
    bea_code = mid[len(BEA_MONSTER_PREFIX):] if mid.startswith(BEA_MONSTER_PREFIX) else None
    if bea_code in OFFICIAL_BEA_MONSTERS:
        kind, traits = OFFICIAL_BEA_MONSTERS[bea_code]
        if row.get("kind") != kind:
            yield "kind", f"공식 종류는 {kind}입니다 (RD-15 R3-D, RD-18 §6.7 D-2)."
        if "taunt" in row and bea_code not in OFFICIAL_BEA_TAUNTS:
            yield "taunt", "이 공식 BEA 몬스터는 도발이 없습니다 (RD-15 R3-D)."
        elif "taunt" not in row and bea_code in OFFICIAL_BEA_TAUNTS:
            yield "taunt", "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-D)."
        if not traits:
            for field in ("effectId", "effectIds"):
                if field in row:
                    yield field, "특성 없는 공식 BEA 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.7 FIX-05)."
        elif len(traits) == 1:
            if "effectIds" in row:
                yield "effectIds", f"공식 특성은 effectId {traits[0]} 하나입니다 (RD-18 §6.7 FIX-05)."
            if row.get("effectId") != traits[0]:
                yield "effectId", f"공식 특성은 {traits[0]}입니다 (RD-18 §6.7 FIX-05)."
        else:
            if "effectId" in row:
                yield "effectId", f"공식 특성 목록은 effectIds [{', '.join(traits)}]입니다 (RD-18 §6.7 FIX-05)."
            if row.get("effectIds") != traits:
                yield "effectIds", f"공식 특성 목록은 [{', '.join(traits)}]입니다 (ATK 증가 → 추가 공격 순서, RD-18 §6.7 FIX-05)."
    # IMP-040D FIX-01: 공식 HOL 몬스터 19종의 이름·종류·클래스·HP/ATK/DEF·도발·특성 목록·허용 필드 고정 (RD-15 R3-A·R3-E, RD-21 PACKAGE-02)
    if mid.startswith(HOL_MONSTER_PREFIX):
        hol_code = mid[len(HOL_MONSTER_PREFIX):]
        if hol_code not in OFFICIAL_HOL_MONSTERS:
            yield "id", "공식 HOL 몬스터 19종에 등록되지 않은 ID입니다 (RD-18 §6.9 FIX-01)."
        else:
            name, hp, atk, df, taunt, traits = OFFICIAL_HOL_MONSTERS[hol_code]
            if row.get("displayName") != name:
                yield "displayName", f"공식 HOL 몬스터 '{mid}'의 displayName은 '{name}'여야 합니다 (RD-18 §6.9 FIX-01)."
            if row.get("kind") != "Normal":
                yield "kind", f"공식 HOL 몬스터 '{mid}'의 kind는 Normal이어야 합니다 (RD-18 §6.9 FIX-01)."
            if row.get("classId") != "CLASS.HOL":
                yield "classId", f"공식 HOL 몬스터 '{mid}'의 classId는 CLASS.HOL이어야 합니다 (RD-18 §6.9 FIX-01)."
            if row.get("hp") != hp:
                yield "hp", f"공식 HOL 몬스터 '{mid}'의 hp는 {hp}여야 합니다 (RD-15 R3-E·RD-21 PACKAGE-02, FIX-01)."
            if row.get("atk") != atk:
                yield "atk", f"공식 HOL 몬스터 '{mid}'의 atk는 {atk}여야 합니다 (RD-15 R3-E, FIX-01)."
            if row.get("def") != df:
                yield "def", f"공식 HOL 몬스터 '{mid}'의 def는 {df}여야 합니다 (RD-15 R3-E, FIX-01)."
            if "taunt" in row and not taunt:
                yield "taunt", "이 공식 HOL 몬스터는 도발이 없습니다 (RD-15 R3-E, FIX-01)."
            elif "taunt" not in row and taunt:
                yield "taunt", "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-E, FIX-01)."
            allowed = {"id", "displayName", "kind", "classId", "hp", "atk", "def"}
            if taunt:
                allowed.add("taunt")
            if not traits:
                for field in ("effectId", "effectIds"):
                    if field in row:
                        yield field, "특성 없는 공식 HOL 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.9 FIX-01)."
            elif len(traits) == 1:
                allowed.add("effectId")
                if "effectIds" in row:
                    yield "effectIds", f"공식 특성은 effectId {traits[0]} 하나입니다 (RD-18 §6.9 FIX-01)."
                if row.get("effectId") != traits[0]:
                    yield "effectId", f"공식 특성은 {traits[0]}입니다 (RD-18 §6.9 FIX-01)."
            else:
                allowed.add("effectIds")
                if "effectId" in row:
                    yield "effectId", f"공식 특성 목록은 effectIds [{', '.join(traits)}]입니다 (RD-18 §6.9 FIX-01)."
                if row.get("effectIds") != traits:
                    yield "effectIds", f"공식 특성 목록은 [{', '.join(traits)}]입니다 (RD-18 §6.9 FIX-01)."
            for extra in sorted(set(row) - allowed):
                if extra not in ("taunt", "effectId", "effectIds"):
                    yield extra, f"공식 HOL 몬스터 '{mid}'에 승인되지 않은 필드입니다 (RD-18 §6.9 FIX-01)."
    # IMP-040E FIX-01: 공식 공용 몬스터 7종의 이름·종류·클래스·HP/ATK/DEF·도발·특성·허용 필드 고정 (RD-15 R4-A, RD-18 §6.11)
    yield from common_monster_attribute_errors(mid, row)


def validate_element_forms(table_rows: dict, errors: list[str]) -> None:
    """D1 일관성: 시작 스킬 TransformElement.formCardId → CardDef.monsterId → AllyMonsterDef.element = 분기 when.element.
    연결된 카드·몬스터가 모두 적재된 경우만 판정한다 (미적재 공식 외부 도메인은 참조 검사가 PendingExternal로 추적)."""
    cards = table_rows.get("CardDef", {})
    monsters = table_rows.get("AllyMonsterDef", {})
    for eid, (_, row) in table_rows.get("EffectDef", {}).items():
        if row.get("kind") != "Composite" or not isinstance(row.get("branches"), list):
            continue
        for branch in row["branches"]:
            if not isinstance(branch, dict) or not isinstance(branch.get("when"), dict) or not isinstance(branch.get("steps"), list):
                continue
            element = branch["when"].get("element")
            if not isinstance(element, str):
                continue
            for step in branch["steps"]:
                if not isinstance(step, dict) or step.get("op") != "TransformElement":
                    continue
                card_id = step.get("formCardId")
                if not isinstance(card_id, str) or card_id not in cards:
                    continue
                monster_id = cards[card_id][1].get("monsterId")
                if not isinstance(monster_id, str) or monster_id not in monsters:
                    continue
                mdom, mrow = monsters[monster_id]
                if mrow.get("element") != element:
                    errors.append(f"{mdom}/AllyMonsterDef/{monster_id}.element: 시작 스킬 '{eid}'의 원소 변환 형태 "
                                  f"'{card_id}'는 원소 {element}여야 합니다 (RD-18 §5 D1).")


# ---------- RD-18 §5·§6.7 (IMP-040C 사용자 A안 승인 D-1~D-6, FIX-01~07): BEA 몬스터·진화 경로·공유 한도 ----------
BEA_MONSTER_PREFIX = "RD15_M_BEA_"
BEA_EFFECT_PREFIX = "EFF.MON.BEA."
BEA_PATH_PREFIX = "EVO.BEA."
BEA_MONSTER_DOMAIN = "monsters-bea.xlsx"
NORMAL_OUTCOME_PATH_ID = "EVO.BEA.00"  # D-2: Normal 결과를 허용하는 유일한 경로 (어린 늑대 첫 전이)
SEED_EFFECT_ID = "EFF.BEA.SEED"
# FIX-05·D-2: 공식 BEA 몬스터 26종의 종류와 직접 특성 목록 (C# MonsterTraitSchema.OfficialBeaMonsters와 같다)
OFFICIAL_BEA_MONSTERS = {
    **{code: ("Normal", []) for code in ("SM01", "NM01", "NM02", "NM03", "NM04", "NM08", "NM10", "NM11", "NM12", "NM13")},
    **{code: ("Normal", [BEA_EFFECT_PREFIX + code]) for code in ("NM05", "NM06", "NM07", "NM09", "NM14", "NM15", "TP01", "TP02")},
    "TP03": ("Normal", [BEA_EFFECT_PREFIX + "TP03.A", BEA_EFFECT_PREFIX + "TP03.B"]),
    **{code: ("Evolution", [BEA_EFFECT_PREFIX + code]) for code in ("EV01", "EV02", "EV03", "EV04", "EV05", "EV06")},
    "EV07": ("Evolution", [BEA_EFFECT_PREFIX + "EV07.A", BEA_EFFECT_PREFIX + "EV07.B"]),
}
OFFICIAL_BEA_TAUNTS = {"NM08", "TP02", "EV06"}
# D-4·FIX-03: 공식 공유 한도 키 4종 -> (진화 전 효과, 진화 후 효과, 연결 경로). RD-18 §6.7 GROUP-01~04.
OFFICIAL_LIMIT_SHARE_KEYS = {
    "LIMIT.MON.BEA.TP01_EV05": (BEA_EFFECT_PREFIX + "TP01", BEA_EFFECT_PREFIX + "EV05", "EVO.BEA.05"),
    "LIMIT.MON.BEA.TP02_EV06": (BEA_EFFECT_PREFIX + "TP02", BEA_EFFECT_PREFIX + "EV06", "EVO.BEA.06"),
    "LIMIT.MON.BEA.TP03A_EV07A": (BEA_EFFECT_PREFIX + "TP03.A", BEA_EFFECT_PREFIX + "EV07.A", "EVO.BEA.07"),
    "LIMIT.MON.BEA.TP03B_EV07B": (BEA_EFFECT_PREFIX + "TP03.B", BEA_EFFECT_PREFIX + "EV07.B", "EVO.BEA.07"),
}


def _official_bea_effects() -> dict[str, dict]:
    life, direct = "ShieldAbsorbAndExpire", "OwnDirectAttackDamage"
    k1, k2, k3, k4 = OFFICIAL_LIMIT_SHARE_KEYS

    def grant(kind, amount, trigger, scope, source=None, **extra):
        spec = {"kind": kind, "applicationMode": "Grant", "amount": amount, "triggerEvent": trigger, "targetScope": scope}
        if source is not None:
            spec["sourceFilter"] = source
        spec.update(extra)
        return spec

    def bundle(key):
        return {"kind": "Composite", "triggerEvent": "OtherAllyEvolved", "targetScope": "EvolvedAlly", "entityCombatLimit": 3,
                "successRule": "BundleTargetBuffed", "limitShareKey": key}

    poison = {"statusId": "STATUS_POISON", "limitScope": "Round", "limitCount": 1, "successRule": "ActualPoisonGainAtLeastOne"}

    def round1(rule, **extra):
        return {"limitScope": "Round", "limitCount": 1, "successRule": rule, **extra}

    shield_rule, atk_rule = "ActualShieldGainAtLeastOne", "ActualAtkGainAtLeastOne"
    specs = {
        "NM05": grant("ApplyStatus", 1, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **poison),
        "NM06": grant("Shield", 2, "OnSummon", "Self", life),
        "NM07": grant("Shield", 3, "OnKill", "Self", direct, **round1(shield_rule)),
        "NM09": grant("AllyAtkAdd", 1, "OnKill", "Self", direct, entityCombatLimit=2, successRule=atk_rule),
        "NM14": grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", life, **round1(shield_rule)),
        "NM15": grant("Shield", 2, "PlayerTurnStart", "EarliestOtherLivingActiveIncompleteAlly", life),
        "TP01": bundle(k1),
        "TP02": grant("Shield", 4, "PlayerTurnStart", "Self", life, entityCombatLimit=2, successRule=shield_rule, limitShareKey=k2),
        "TP03.A": grant("AllyAtkAdd", 2, "OnKill", "Self", direct, entityCombatLimit=2, successRule=atk_rule, limitShareKey=k3),
        "TP03.B": grant("ExtraAttack", 1, "OnKill", "Self", direct, **round1("ExtraAttackGranted", limitShareKey=k4)),
        "EV01": grant("Shield", 2, "PlayerTurnStart", "Self", life),
        "EV02": grant("AllyAtkAdd", 1, "OnKill", "Self", direct, entityCombatLimit=2, successRule=atk_rule),
        "EV03": grant("ApplyStatus", 2, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", **poison),
        "EV04": grant("ExtraAttack", 1, "OnKill", "Self", direct, **round1("ExtraAttackGranted")),
        "EV05": bundle(k1),
        "EV06": grant("Shield", 6, "PlayerTurnStart", "Self", life, entityCombatLimit=3, successRule=shield_rule, limitShareKey=k2),
        "EV07.A": grant("AllyAtkAdd", 2, "OnKill", "Self", direct, entityCombatLimit=2, successRule=atk_rule, limitShareKey=k3),
        "EV07.B": grant("ExtraAttack", 1, "OnKill", "Self", direct, **round1("ExtraAttackGranted", limitShareKey=k4)),
    }
    return {BEA_EFFECT_PREFIX + code: spec for code, spec in specs.items()}


# FIX-01·03·04·05: 공식 BEA 몬스터 특성 18종의 루트 필드 집합과 값 (id·displayName·branches 제외). C# OfficialBeaEffects와 같다.
OFFICIAL_BEA_EFFECTS = _official_bea_effects()
# FIX-01·D-1~D-3: 공식 BEA 진화 경로 8종 -> (출발, 단일 결과 또는 outcomes 목록, requiresActivation). requiredRounds는 모두 2다.
OFFICIAL_BEA_PATHS = {
    "EVO.BEA.00": (BEA_MONSTER_PREFIX + "SM01", [(BEA_MONSTER_PREFIX + "NM10", 90), (BEA_MONSTER_PREFIX + "NM11", 10)], True),
    **{f"EVO.BEA.0{i}": (BEA_MONSTER_PREFIX + frm, BEA_MONSTER_PREFIX + to, False)
       for i, (frm, to) in enumerate((("NM10", "EV01"), ("NM11", "EV02"), ("NM12", "EV03"), ("NM13", "EV04"),
                                      ("TP01", "EV05"), ("TP02", "EV06"), ("TP03", "EV07")), 1)},
}
OFFICIAL_REQUIRED_ROUNDS, OFFICIAL_SINGLE_WEIGHT = 2, 100
SHARED_LIMIT_FIELDS = ("kind", "triggerEvent", "targetScope", "sourceFilter", "successRule", "limitScope", "limitCount")


def _same_scalar(actual, expected) -> bool:
    if isinstance(expected, str):
        return isinstance(actual, str) and actual == expected
    return type(actual) is int and actual == expected


def bea_effect_contract_errors(eid: str, row: dict):
    """FIX-01·03·05 (RD-18 §6.7): 공식 BEA 몬스터 특성 18종의 필드 집합·값, limitShareKey 공식 키·효과 쌍.
    C# MonsterTraitSchema.ValidateBeaEffectContract와 같은 판정."""
    if "limitShareKey" in row:
        key = row["limitShareKey"]
        if not isinstance(key, str) or key not in OFFICIAL_LIMIT_SHARE_KEYS:
            yield "limitShareKey", "limitShareKey는 공식 공유 키 4종 중 하나여야 합니다 (RD-18 §6.7 D-4)."
        elif eid not in OFFICIAL_LIMIT_SHARE_KEYS[key][:2]:
            pre, post, _ = OFFICIAL_LIMIT_SHARE_KEYS[key]
            yield "limitShareKey", f"공유 키 '{key}'는 {pre}·{post}만 쓸 수 있습니다 (RD-18 §6.7 FIX-03)."
    spec = OFFICIAL_BEA_EFFECTS.get(eid)
    if spec is None:
        if eid.startswith(BEA_EFFECT_PREFIX):
            yield "id", "공식 BEA 몬스터 특성 18종이 아닌 효과 ID입니다 (RD-18 §6.7 FIX-05)."
        return
    for field, expected in spec.items():
        if field not in row or not _same_scalar(row[field], expected):
            yield field, f"공식 BEA 특성 '{eid}'의 {field}는 {expected}여야 합니다 (RD-15 R3-D, RD-18 §6.7 FIX-05)."
    for field in sorted(row.keys() - spec.keys() - {"id", "displayName", "branches"}):
        yield field, f"공식 BEA 특성 '{eid}'에 승인되지 않은 필드입니다 (RD-18 §6.7 FIX-05)."


def evolution_path_results(row: dict) -> list[tuple[str, str]]:
    """진화 경로의 결과 (필드, 몬스터 ID). outcomes가 있으면 outcomes[i].monsterId, 없으면 toMonsterId."""
    if "outcomes" in row:
        outcomes = row["outcomes"] if isinstance(row["outcomes"], list) else []
        return [(f"outcomes[{i}].monsterId", o["monsterId"]) for i, o in enumerate(outcomes)
                if isinstance(o, dict) and isinstance(o.get("monsterId"), str) and o["monsterId"].strip()]
    to = row.get("toMonsterId")
    return [("toMonsterId", to)] if isinstance(to, str) and to.strip() else []


def evolution_path_row_errors(pid: str, row: dict, monster_kind):
    """D-1~D-3·FIX-01·02·06 (RD-18 §5·§6.7): outcomes 형식·배타성, 단계 정보, 출발·결과 종류와 도메인, 공식 경로 결합.
    (참조할 outcomes 필드 목록, 오류 목록)을 돌려준다. C# MonsterTraitSchema.ValidateEvolutionPathRow와 같은 판정."""
    refs, errs = [], []
    if pid.startswith(BEA_PATH_PREFIX) and pid not in OFFICIAL_BEA_PATHS:
        errs.append(("id", "공식 BEA 진화 경로 8종이 아닌 ID입니다 (공식 경로 ID 분할 금지, RD-18 §6.7 FIX-01)."))
    has_outcomes = "outcomes" in row
    if has_outcomes:
        for field in ("toMonsterId", "weight"):
            if field in row:
                errs.append((field, "outcomes와 toMonsterId·weight는 함께 쓸 수 없습니다 (RD-18 §6.7 D-1)."))
        outcomes = row["outcomes"]
        if not isinstance(outcomes, list) or len(outcomes) < 2:
            errs.append(("outcomes", "결과 2개 이상의 배열이어야 합니다. 결과 1개는 toMonsterId·weight를 씁니다 (RD-18 §6.7 D-1)."))
        else:
            seen: set[str] = set()
            for i, outcome in enumerate(outcomes):
                path = f"outcomes[{i}]"
                if not isinstance(outcome, dict) or outcome.keys() != {"monsterId", "weight"}:
                    errs.append((path, "{monsterId, weight} 객체여야 합니다 (RD-18 §6.7 D-1)."))
                    continue
                monster = outcome["monsterId"]
                if not isinstance(monster, str) or not monster.strip():
                    errs.append((path + ".monsterId", "비어 있지 않은 문자열이어야 합니다."))
                elif monster in seen:
                    errs.append((path + ".monsterId", f"중복 결과 '{monster}' (RD-18 §6.7 D-1)."))
                else:
                    seen.add(monster)
                    refs.append((path + ".monsterId", monster))
                if not positive_int(outcome["weight"]):
                    errs.append((path + ".weight", "양의 정수 가중치가 필요합니다 (RD-18 §6.7 D-1)."))
    if "requiredRounds" in row and not positive_int(row["requiredRounds"]):
        errs.append(("requiredRounds", "양의 정수여야 합니다 (RD-18 §6.7 D-3)."))
    if "requiresActivation" in row and not isinstance(row["requiresActivation"], bool):
        errs.append(("requiresActivation", "boolean이어야 합니다 (생략 = false, RD-18 §6.7 D-3)."))

    # D-2: 출발은 Normal, 결과는 Evolution. Normal 결과는 EVO.BEA.00의 outcomes만 허용한다.
    frm = row.get("fromMonsterId") if isinstance(row.get("fromMonsterId"), str) else None
    from_kind = monster_kind(frm) if frm else None
    if from_kind is not None and from_kind != "Normal":
        errs.append(("fromMonsterId", f"진화 출발은 Normal 몬스터여야 합니다 (실제: {from_kind}, RD-18 §6.7 D-2)."))
    results = evolution_path_results(row)
    for field, monster in results:
        kind = monster_kind(monster)
        if kind is None or kind == "Evolution" or (kind == "Normal" and has_outcomes and pid == NORMAL_OUTCOME_PATH_ID):
            continue
        errs.append((field, f"Normal 결과는 {NORMAL_OUTCOME_PATH_ID}만 허용됩니다 (RD-18 §6.7 D-2)." if kind == "Normal"
                     else f"진화 결과는 Evolution 종류의 AllyMonsterDef여야 합니다 (실제: {kind})."))
    # FIX-06: 진화 경로는 BEA 몬스터 도메인 몬스터만 연결한다 (도메인을 정할 수 없는 ID는 판정하지 않는다).
    for field, monster in [("fromMonsterId", frm)] + results:
        owner = resolve_row_owner("AllyMonsterDef", monster) if monster else None
        if owner is not None and owner != BEA_MONSTER_DOMAIN:
            errs.append((field, f"진화 경로는 {BEA_MONSTER_DOMAIN} 몬스터만 연결합니다 (실제: {owner}, RD-18 §6.7 FIX-06)."))

    # FIX-01: 공식 경로 ID와 출발·결과·순서·가중치·requiredRounds·requiresActivation·필드 집합을 결합해 강제한다.
    if pid in OFFICIAL_BEA_PATHS:
        official_from, official_result, activation = OFFICIAL_BEA_PATHS[pid]
        if frm != official_from:
            errs.append(("fromMonsterId", f"공식 경로 '{pid}'의 출발은 {official_from}입니다 (RD-18 부록 §6, FIX-01)."))
        allowed = {"id", "displayName", "kind", "fromMonsterId", "requiredRounds", "requiresActivation"}
        if isinstance(official_result, list):
            allowed.add("outcomes")
            expected = [{"monsterId": m, "weight": w} for m, w in official_result]
            actual = row.get("outcomes")
            same = (isinstance(actual, list) and len(actual) == len(expected)
                    and all(isinstance(a, dict) and a.get("monsterId") == e["monsterId"] and positive_int(a.get("weight"))
                            and a["weight"] == e["weight"] for a, e in zip(actual, expected)))
            if not same:
                text = ", ".join(f"{m} {w}" for m, w in official_result)
                errs.append(("outcomes", f"공식 경로 '{pid}'의 결과 순서·가중치는 [{text}]입니다 (RNG 구간 0~89·90~99, RD-18 §6.7 D-1·FIX-01)."))
        else:
            allowed |= {"toMonsterId", "weight"}
            if results != [("toMonsterId", official_result)]:
                errs.append(("toMonsterId", f"공식 경로 '{pid}'의 결과는 toMonsterId {official_result}입니다 (RD-18 부록 §6, FIX-01)."))
            if not (positive_int(row.get("weight")) and row["weight"] == OFFICIAL_SINGLE_WEIGHT):
                errs.append(("weight", f"공식 단일 결과 경로 '{pid}'의 weight는 {OFFICIAL_SINGLE_WEIGHT}입니다 (RD-18 §6.7 FIX-01)."))
        if not (positive_int(row.get("requiredRounds")) and row["requiredRounds"] == OFFICIAL_REQUIRED_ROUNDS):
            errs.append(("requiredRounds", f"공식 경로 '{pid}'의 requiredRounds는 {OFFICIAL_REQUIRED_ROUNDS}입니다 (RD-15 R3-D, RD-18 §6.7 D-3)."))
        if row.get("requiresActivation") is not activation:
            errs.append(("requiresActivation", f"공식 경로 '{pid}'의 requiresActivation은 {'true' if activation else 'false'}입니다 (RD-18 §6.7 D-3)."))
        for field in sorted(row.keys() - allowed):
            errs.append((field, f"공식 경로 '{pid}'에 승인되지 않은 필드입니다 (RD-18 §6.7 FIX-02)."))
    return refs, errs


def _same_raw(a, b) -> bool:
    if a is None or b is None:
        return a is None and b is None
    if isinstance(a, str) or isinstance(b, str) or isinstance(a, bool) or isinstance(b, bool):
        return type(a) is type(b) and a == b
    return a == b


def validate_evolution_relations(table_rows: dict, errors: list[str]) -> None:
    """FIX-03·FIX-06 (RD-18 §6.7): 경로 간 관계. 출발당 경로 1개, 결과 몬스터당 경로 1개, 공식 BEA 몬스터가 있으면 공식 경로 8종 필수,
    Evolution 몬스터의 독립 카드 금지, 활성화 효과는 requiresActivation 경로만 참조 (EFF.BEA.SEED → EVO.BEA.00),
    공유 키 효과 쌍은 같은 진화 경로의 출발·결과 몬스터 특성이며 kind·발동·성공 판정·한도가 맞물린다.
    C# MonsterTraitSchema.ValidateEvolutionRelations와 같은 판정."""
    paths = table_rows.get("EvolutionPathDef", {})
    monsters = table_rows.get("AllyMonsterDef", {})
    cards = table_rows.get("CardDef", {})
    effects = table_rows.get("EffectDef", {})
    from_owners: dict[str, str] = {}
    result_owners: dict[str, str] = {}
    for pid in sorted(paths):
        dom, row = paths[pid]
        frm = row.get("fromMonsterId")
        if isinstance(frm, str) and frm.strip():
            if frm in from_owners:
                errors.append(f"{dom}/EvolutionPathDef/{pid}.fromMonsterId: 출발 몬스터당 진화 경로는 1개입니다 "
                              f"(이미 {from_owners[frm]}, RD-18 §6.7 FIX-06).")
            else:
                from_owners[frm] = pid
        for field, monster in evolution_path_results(row):
            if monster in result_owners:
                errors.append(f"{dom}/EvolutionPathDef/{pid}.{field}: 결과 몬스터는 한 진화 경로의 결과만 될 수 있습니다 "
                              f"(이미 {result_owners[monster]}, RD-18 §6.7 FIX-06).")
            else:
                result_owners[monster] = pid

    if any(m.startswith(BEA_MONSTER_PREFIX) and m[len(BEA_MONSTER_PREFIX):] in OFFICIAL_BEA_MONSTERS for m in monsters):
        for pid in OFFICIAL_BEA_PATHS:
            if pid not in paths:
                errors.append(f"{BEA_MONSTER_DOMAIN}/EvolutionPathDef/{pid}.id: 공식 BEA 몬스터가 적재되면 공식 진화 경로 8종이 "
                              "모두 필요합니다 (RD-18 부록 §6, FIX-06).")

    for cid, (dom, row) in cards.items():
        monster_id = row.get("monsterId")
        if isinstance(monster_id, str) and monster_id in monsters and monsters[monster_id][1].get("kind") == "Evolution":
            errors.append(f"{dom}/CardDef/{cid}.monsterId: 진화 전용(Evolution) 몬스터는 독립 카드·보상 풀에 들어갈 수 없습니다 "
                          "(RD-15 R3-D, RD-18 §6.7 FIX-06).")

    for eid, (dom, row) in effects.items():
        if row.get("kind") != "Composite" or not isinstance(row.get("branches"), list):
            continue
        for i, branch in enumerate(row["branches"]):
            if not isinstance(branch, dict) or not isinstance(branch.get("steps"), list):
                continue
            for j, step in enumerate(branch["steps"]):
                if not isinstance(step, dict) or step.get("op") != "ActivateEvolution" or not isinstance(step.get("pathId"), str):
                    continue
                path_id = step["pathId"]
                where = f"{dom}/EffectDef/{eid}.branches[{i}].steps[{j}].pathId"
                if eid == SEED_EFFECT_ID and path_id != NORMAL_OUTCOME_PATH_ID:
                    errors.append(f"{where}: {SEED_EFFECT_ID}는 {NORMAL_OUTCOME_PATH_ID}를 활성화합니다 (RD-18 부록 §6·§6.7 FIX-06).")
                if path_id in paths and paths[path_id][1].get("requiresActivation") is not True:
                    errors.append(f"{where}: 진화 활성화 효과는 requiresActivation=true 경로만 참조합니다 (RD-18 §6.7 D-3·FIX-06).")

    # FIX-03: 공유 키 효과 쌍의 결합 검증
    trait_owners: dict[str, str] = {}
    for mid, (_, row) in monsters.items():
        for _, eid in monster_effect_fields(row):
            trait_owners.setdefault(eid, mid)
    for key, (pre_id, post_id, _) in OFFICIAL_LIMIT_SHARE_KEYS.items():
        if pre_id not in effects or post_id not in effects:
            continue
        pre, (dom, post) = effects[pre_id][1], effects[post_id]
        where = f"{dom}/EffectDef/{post_id}"
        for field in SHARED_LIMIT_FIELDS:
            if not _same_raw(pre.get(field), post.get(field)):
                errors.append(f"{where}.{field}: 공유 키 '{key}'의 두 효과는 {field}가 같아야 합니다 "
                              f"({pre_id}: {pre.get(field)}, RD-18 §6.7 D-4·FIX-03).")
        pre_limit, post_limit = pre.get("entityCombatLimit"), post.get("entityCombatLimit")
        pre_has, post_has = positive_int(pre_limit), positive_int(post_limit)
        if pre_has != post_has or (pre_has and post_limit < pre_limit):
            errors.append(f"{where}.entityCombatLimit: 공유 키 '{key}'의 진화 후 개체당 전투 한도는 진화 전 한도 이상의 합산 한도여야 합니다 "
                          "(RD-18 §6.7 D-4).")
        pre_monster, post_monster = trait_owners.get(pre_id), trait_owners.get(post_id)
        if pre_monster is None or post_monster is None:
            continue
        linked = any(p.get("fromMonsterId") == pre_monster and any(m == post_monster for _, m in evolution_path_results(p))
                     for _, p in paths.values())
        if not linked:
            errors.append(f"{where}.limitShareKey: 공유 키 '{key}'는 한 진화 경로의 출발({pre_monster})·결과({post_monster}) "
                          "몬스터 특성끼리만 공유합니다 (RD-18 §6.7 D-4·FIX-03).")


def fusion_recipe_relation_errors(row: dict, monster_kind):
    """RD-18 §16.2: 재료 A·B는 서로 다르고 융합 결과가 아니다. 종류를 모르는 ID(미적재)는 판정하지 않는다."""
    a, b = row.get("materialAId"), row.get("materialBId")
    if isinstance(a, str) and a and a == b:
        yield "materialBId", "융합 재료 A와 B는 서로 달라야 합니다 (RD-18 §16.2)."
    for field, material in (("materialAId", a), ("materialBId", b)):
        if isinstance(material, str) and material and monster_kind(material) == "Fusion":
            yield field, "융합 결과 몬스터는 융합 재료가 될 수 없습니다 (RD-18 §16.2)."


# ---------- RD-18 §6.9 (IMP-040D 사용자 A안 승인 D-1~D-3, FIX-01~07): HOL 몬스터·효과·부활 이벤트 트리거 ----------
HOL_MONSTER_PREFIX = "RD15_M_HOL_"
HOL_EFFECT_PREFIX = "EFF.MON.HOL."
HOL_MONSTER_DOMAIN = "monsters-hol.xlsx"
VALKYRIE_MONSTER_ID = "RD15_M_HOL_TP01"
VALKYRIE_BUNDLE_EFFECT_ID = "EFF.MON.HOL.TP01.B"
REVIVE_TRIGGER_EVENTS = {"OnSelfRevived", "OtherAllyRevived", "OnSummonOrSelfRevived"}


def is_revive_trigger_effect(row: dict) -> bool:
    return isinstance(row.get("triggerEvent"), str) and row["triggerEvent"] in REVIVE_TRIGGER_EVENTS


OFFICIAL_HOL_MONSTERS = {
    "SM01": ("견습 기사", 6, 2, 0, False, []),
    "NM01": ("이단 심판관", 6, 3, 0, False, []),
    "NM02": ("철퇴병", 7, 2, 0, False, []),
    "NM03": ("고위 심판관", 7, 6, 0, False, []),
    "NM04": ("빛의 창병", 9, 5, 0, False, []),
    "NM05": ("방패병", 9, 2, 2, True, []),
    "NM06": ("신성한 수도사", 5, 2, 1, False, [HOL_EFFECT_PREFIX + "NM06"]),
    "NM07": ("견습 사제", 5, 2, 0, False, [HOL_EFFECT_PREFIX + "NM07"]),
    "NM08": ("분향의 시종", 6, 2, 0, False, [HOL_EFFECT_PREFIX + "NM08"]),
    "NM09": ("구원자", 8, 3, 1, False, [HOL_EFFECT_PREFIX + "NM09"]),
    "NM10": ("성소 수호자", 8, 3, 1, False, [HOL_EFFECT_PREFIX + "NM10"]),
    "NM11": ("축복받은 성기사", 7, 5, 0, False, [HOL_EFFECT_PREFIX + "NM11"]),
    "NM12": ("성소 종지기", 6, 2, 0, False, [HOL_EFFECT_PREFIX + "NM12"]),
    "NM13": ("전장의 부제", 8, 4, 0, False, [HOL_EFFECT_PREFIX + "NM13"]),
    "NM14": ("순례의 수문장", 9, 2, 1, True, [HOL_EFFECT_PREFIX + "NM14"]),
    "NM15": ("서임 기사", 8, 4, 0, False, [HOL_EFFECT_PREFIX + "NM15"]),
    "TP01": ("발키리", 12, 8, 1, False, [HOL_EFFECT_PREFIX + "TP01.A", HOL_EFFECT_PREFIX + "TP01.B"]),
    "TP02": ("대천사", 14, 5, 2, False, [HOL_EFFECT_PREFIX + "TP02.A", HOL_EFFECT_PREFIX + "TP02.B"]),
    "TP03": ("성역 기사", 15, 4, 0, True, [HOL_EFFECT_PREFIX + "TP03.A", HOL_EFFECT_PREFIX + "TP03.B"]),
}

OFFICIAL_HOL_MONSTER_EFFECTS = {
    HOL_EFFECT_PREFIX + "NM06": {"kind": "Heal", "applicationMode": "Grant", "amount": 2,
                                 "triggerEvent": "OnSummon", "targetScope": "OptionalSelectedOtherHealableAlly"},
    HOL_EFFECT_PREFIX + "NM07": {"kind": "Heal", "applicationMode": "Grant", "amount": 2,
                                 "triggerEvent": "PlayerTurnStart", "targetScope": "MostDamagedOtherHealableAllyTieByOrder",
                                 "entityCombatLimit": 2, "successRule": "ActualHealAtLeastOne"},
    HOL_EFFECT_PREFIX + "NM08": {"kind": "RemoveStatus", "applicationMode": "Grant",
                                 "triggerEvent": "OnSummon", "targetScope": "OptionalSelectedOtherPoisonedAlly",
                                 "sourceFilter": "RemoveAllStacks", "statusId": "STATUS_POISON"},
    HOL_EFFECT_PREFIX + "NM09": {"kind": "Heal", "applicationMode": "Grant", "amount": 4,
                                 "triggerEvent": "OnSummon", "targetScope": "OptionalSelectedOtherHealableAlly"},
    HOL_EFFECT_PREFIX + "NM10": {"kind": "Shield", "applicationMode": "Grant", "amount": 5,
                                 "triggerEvent": "OnSelfRevived", "targetScope": "Self", "sourceFilter": "ShieldAbsorbAndExpire"},
    HOL_EFFECT_PREFIX + "NM11": {"kind": "ApplyStatus", "applicationMode": "Grant", "amount": 1,
                                 "triggerEvent": "OnSelfRevived", "targetScope": "AllEnemyMonsters", "statusId": "STATUS_WEAK"},
    HOL_EFFECT_PREFIX + "NM12": {"kind": "Shield", "applicationMode": "Grant", "amount": 3,
                                 "triggerEvent": "OtherAllyRevived", "targetScope": "RevivedAlly", "sourceFilter": "ShieldAbsorbAndExpire",
                                 "limitScope": "Round", "limitCount": 1, "successRule": "ActualShieldGainAtLeastOne"},
    HOL_EFFECT_PREFIX + "NM13": {"kind": "Damage", "applicationMode": "Grant", "amount": 3,
                                 "triggerEvent": "OtherAllyRevived", "targetScope": "EarliestLivingEnemy", "sourceFilter": "SkillDamageFormula",
                                 "limitScope": "Round", "limitCount": 1, "successRule": "DamageEventRecorded"},
    HOL_EFFECT_PREFIX + "NM14": {"kind": "Shield", "applicationMode": "Grant", "amount": 4,
                                 "triggerEvent": "OnSelfRevived", "targetScope": "Self", "sourceFilter": "ShieldAbsorbAndExpire"},
    HOL_EFFECT_PREFIX + "NM15": {"kind": "Heal", "applicationMode": "Grant", "amount": 4,
                                 "triggerEvent": "OnSelfRevived", "targetScope": "MostDamagedOtherHealableAllyTieByOrder"},
    HOL_EFFECT_PREFIX + "TP01.A": {"kind": "Heal", "applicationMode": "Grant", "amount": 3,
                                   "triggerEvent": "OnSelfRevived", "targetScope": "OtherLivingAllyMonsters",
                                   "originalCardCombatLimit": 1, "successRule": "AnyTargetActualHealAtLeastOne"},
    HOL_EFFECT_PREFIX + "TP01.B": {"kind": "Composite",
                                   "triggerEvent": "OtherAllyRevived", "targetScope": "RevivedAlly",
                                   "originalCardCombatLimit": 3, "successRule": "BundleTargetBuffed"},
    HOL_EFFECT_PREFIX + "TP02.A": {"kind": "Heal", "applicationMode": "Grant", "amount": 3,
                                   "triggerEvent": "OnSummon", "targetScope": "OtherLivingAllyMonsters",
                                   "originalCardCombatLimit": 1, "successRule": "AnyTargetActualHealAtLeastOne"},
    HOL_EFFECT_PREFIX + "TP02.B": {"kind": "Heal", "applicationMode": "Grant", "amount": 4,
                                   "triggerEvent": "PlayerTurnStart", "targetScope": "MostDamagedOtherHealableAllyTieByOrder",
                                   "originalCardCombatLimit": 3, "successRule": "ActualHealAtLeastOne"},
    HOL_EFFECT_PREFIX + "TP03.A": {"kind": "Shield", "applicationMode": "Grant", "amount": 3,
                                   "triggerEvent": "OnSummonOrSelfRevived", "targetScope": "Self", "sourceFilter": "ShieldAbsorbAndExpire",
                                   "originalCardCombatLimit": 2, "successRule": "ActualShieldGainAtLeastOne"},
    HOL_EFFECT_PREFIX + "TP03.B": {"kind": "Shield", "applicationMode": "Grant", "amount": 3,
                                   "triggerEvent": "OtherAllyActualHealed", "targetScope": "Self", "sourceFilter": "OtherAllyPositiveHealNotRevive",
                                   "limitScope": "Round", "limitCount": 1, "originalCardCombatLimit": 3, "successRule": "ActualShieldGainAtLeastOne"},
}


def hol_monster_effect_contract_errors(eid: str, row: dict):
    """IMP-040D FIX-01·02·04·06·D-3 (RD-18 §6.9). C# MonsterTraitSchema.ValidateHolEffectContract와 같은 판정."""
    if is_revive_trigger_effect(row) and resolve_row_owner("EffectDef", eid) != HOL_MONSTER_DOMAIN:
        yield "triggerEvent", (
            "부활 이벤트 수신 트리거(OnSelfRevived/OtherAllyRevived/OnSummonOrSelfRevived)는 "
            "CLASS.HOL 소유 아군 몬스터 효과(monsters-hol.xlsx)만 사용할 수 있습니다 (RD08-R06, RD-08 §4.3 G2)."
        )
    spec = OFFICIAL_HOL_MONSTER_EFFECTS.get(eid)
    if spec is None:
        if eid.startswith(HOL_EFFECT_PREFIX):
            yield "id", "공식 HOL 몬스터 특성 16종에 등록되지 않은 ID입니다 (RD-18 §6.9 FIX-01)."
        return
    for field, expected in spec.items():
        if field not in row or not _same_scalar(row[field], expected):
            yield field, f"공식 HOL 몬스터 특성 '{eid}'의 {field}는 {expected}여야 합니다 (RD-15 R3-E, RD-18 §6.9 FIX-01)."
    for field in sorted(k for k in row if k not in ("id", "displayName", "branches") and k not in spec):
        yield field, f"공식 HOL 몬스터 특성 '{eid}'에 승인되지 않은 필드입니다 (RD-18 §6.9 FIX-01)."


# ---------- RD-18 §6.11 (IMP-040E 사용자 A안 승인 D-1~D-3, FIX-01~08): 공용 몬스터 7종·특성 4종 ----------
COM_MONSTER_PREFIX = "RD15_M_G"
COM_EFFECT_PREFIX = "EFF.MON.COM."
OFFICIAL_COM_MONSTERS = {
    "G10": ("예비 교대병", 5, 2, 0, False, [COM_EFFECT_PREFIX + "G10"]),
    "G11": ("쇠뇌 지원병", 7, 4, 0, False, [COM_EFFECT_PREFIX + "G11"]),
    "G09": ("전선 방벽병", 8, 2, 2, True, []),
    "G25": ("중열 보병", 8, 3, 1, False, []),
    "G26": ("전열 호위병", 8, 2, 1, False, [COM_EFFECT_PREFIX + "G26"]),
    "G12": ("포대 운반병", 12, 3, 1, False, [COM_EFFECT_PREFIX + "G12"]),
    "G01": ("중갑 수비병", 14, 2, 2, False, []),
}
OFFICIAL_COM_MONSTER_EFFECTS = {
    COM_EFFECT_PREFIX + "G10": {"displayName": "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield", "kind": "Shield",
                                "applicationMode": "Grant", "amount": 1, "triggerEvent": "OnSummon",
                                "targetScope": "EarliestOtherLivingAlly", "sourceFilter": "ShieldAbsorbAndExpire"},
    COM_EFFECT_PREFIX + "G11": {"displayName": "쇠뇌 지원병 · 소환 시 가장 이른 적 몬스터 피해", "kind": "Damage",
                                "applicationMode": "Grant", "amount": 2, "triggerEvent": "OnSummon",
                                "targetScope": "EarliestLivingEnemyMonster", "sourceFilter": "SkillDamageFormula"},
    COM_EFFECT_PREFIX + "G26": {"displayName": "전열 호위병 · 턴 시작 가장 이른 다른 아군 Shield", "kind": "Shield",
                                "applicationMode": "Grant", "amount": 2, "triggerEvent": "PlayerTurnStart",
                                "targetScope": "EarliestOtherLivingAlly", "sourceFilter": "ShieldAbsorbAndExpire",
                                "originalCardCombatLimit": 2, "successRule": "ActualShieldGainAtLeastOne"},
    COM_EFFECT_PREFIX + "G12": {"displayName": "포대 운반병 · 소환 시 적 몬스터 전체 피해", "kind": "Damage",
                                "applicationMode": "Grant", "amount": 2, "triggerEvent": "OnSummon",
                                "targetScope": "AllEnemyMonsters", "sourceFilter": "SkillDamageFormula"},
}
# D-2·D-3: 공용 몬스터 특성 전용 대상 범위. 다른 효과가 빌려 쓰지 못한다.
COM_ONLY_TARGET_SCOPES = {
    "EarliestOtherLivingAlly": (COM_EFFECT_PREFIX + "G10", COM_EFFECT_PREFIX + "G26"),
    "EarliestLivingEnemyMonster": (COM_EFFECT_PREFIX + "G11",),
}


def common_monster_attribute_errors(mid: str, row: dict):
    """IMP-040E FIX-01 (RD-18 §6.11). C# MonsterTraitSchema.ValidateCommonMonsterAttributes와 같은 판정.
    ID 자체로 계약을 켠다 (데이터 존재·문맥으로 추론하지 않는다)."""
    if not mid.startswith(COM_MONSTER_PREFIX):
        if row.get("classId") == "COM":
            yield "classId", "classId COM 아군 몬스터는 공식 공용 몬스터 7종(RD15_M_G*)뿐입니다 (RD-18 §6.11 FIX-01)."
        return
    code = mid[len(COM_MONSTER_PREFIX) - 1:]
    if code not in OFFICIAL_COM_MONSTERS:
        yield "id", "공식 공용 몬스터 7종에 등록되지 않은 ID입니다 (RD-18 §6.11 FIX-01)."
        return
    name, hp, atk, df, taunt, traits = OFFICIAL_COM_MONSTERS[code]
    if row.get("displayName") != name:
        yield "displayName", f"공식 공용 몬스터 '{mid}'의 displayName은 '{name}'여야 합니다 (RD-18 §6.11 FIX-01)."
    if row.get("kind") != "Normal":
        yield "kind", f"공식 공용 몬스터 '{mid}'의 kind는 Normal이어야 합니다 (RD-18 §6.11 FIX-01)."
    if row.get("classId") != "COM":
        yield "classId", f"공식 공용 몬스터 '{mid}'의 classId는 COM이어야 합니다 (RD-18 §6.11 FIX-01)."
    for stat, expected in (("hp", hp), ("atk", atk), ("def", df)):
        if not _same_scalar(row.get(stat), expected):
            yield stat, f"공식 공용 몬스터 '{mid}'의 {stat}는 {expected}여야 합니다 (RD-15 R4-A, RD-18 §6.11 FIX-01)."
    if "taunt" in row and not taunt:
        yield "taunt", "이 공식 공용 몬스터는 도발이 없습니다 (RD-15 R4-A, RD-18 §6.11 FIX-01)."
    elif "taunt" not in row and taunt:
        yield "taunt", "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R4-A, RD-18 §6.11 FIX-01)."
    allowed = {"id", "displayName", "kind", "classId", "hp", "atk", "def"}
    if taunt:
        allowed.add("taunt")
    if "effectIds" in row:
        yield "effectIds", "공식 공용 몬스터는 effectIds를 쓰지 않습니다 (특성 최대 1개, RD-18 §6.11 FIX-01)."
    if not traits:
        if "effectId" in row:
            yield "effectId", "특성 없는 공식 공용 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.11 FIX-01)."
    else:
        allowed.add("effectId")
        if row.get("effectId") != traits[0]:
            yield "effectId", f"공식 특성은 {traits[0]}입니다 (RD-18 §6.11 FIX-01)."
    for extra in sorted(set(row) - allowed - {"taunt", "effectId", "effectIds"}):
        yield extra, f"공식 공용 몬스터 '{mid}'에 승인되지 않은 필드입니다 (RD-18 §6.11 FIX-01)."


def common_monster_effect_contract_errors(eid: str, row: dict):
    """IMP-040E D-1~D-3·FIX-02 (RD-18 §6.11). C# MonsterTraitSchema.ValidateCommonMonsterEffectContract와 같은 판정."""
    scope = row.get("targetScope")
    if isinstance(scope, str) and scope in COM_ONLY_TARGET_SCOPES and eid not in COM_ONLY_TARGET_SCOPES[scope]:
        yield "targetScope", (f"대상 범위 {scope}는 공식 공용 몬스터 특성 전용입니다 "
                              f"({', '.join(COM_ONLY_TARGET_SCOPES[scope])}, RD-18 §6.11 D-2·D-3).")
    spec = OFFICIAL_COM_MONSTER_EFFECTS.get(eid)
    if spec is None:
        if eid.startswith(COM_EFFECT_PREFIX):
            yield "id", "공식 공용 몬스터 특성 4종에 등록되지 않은 ID입니다 (RD-18 §6.11 FIX-02)."
        return
    for field, expected in spec.items():
        if field not in row or not _same_scalar(row[field], expected):
            yield field, f"공식 공용 몬스터 특성 '{eid}'의 {field}는 {expected}여야 합니다 (RD-15 R4-A, RD-18 §6.11 FIX-02)."
    for field in sorted(k for k in row if k != "id" and k not in spec):
        yield field, f"공식 공용 몬스터 특성 '{eid}'에 승인되지 않은 필드입니다 (RD-18 §6.11 FIX-02)."


# ---------- RD-18 §6.12 (IMP-041A 사용자 승인 D-1~D-4, FIX-01~08): 일반·정예 적 20종·적 효과 6종 ----------
# C# EnemyDataSchema와 같은 판정이다. 행동 데이터는 enemies.xlsx 행이 원본이고, 여기 값은 승인 값 대조에만 쓴다 (D-1).
# 실행(공격 횟수·부가 효과·소환·저주·도발)과 전투 원인 ID 발급은 ENEMY-RT-01~03 (OWNER-UNRESOLVED, IMP-044 이전 필수 해결) 책임이다.
ENEMY_DOMAIN = "enemies.xlsx"
ENEMY_EFFECT_PREFIX = "EFF.ENE."
ENEMY_L4_EFFECT = ENEMY_EFFECT_PREFIX + "L4"


def _official_enemy(name, kind, floor, hp, atk, df, attack_count=1, **extra):
    return dict(displayName=name, kind=kind, floor=floor, hp=hp, atk=atk, **{"def": df},
                actionClass="DirectAttack", attackCount=attack_count, **extra)


_ELITE_SUMMON = dict(summonCount=1, summonCombatLimit=1)
OFFICIAL_ENEMIES = {
    "RD16-N11": _official_enemy("해골 병사", "Normal", 1, 8, 2, 0),
    "RD16-N12": _official_enemy("시체 벌레", "Normal", 1, 10, 3, 0, combatSpawnLimit=1),
    "RD16-N13": _official_enemy("뼈 방패", "Normal", 1, 8, 2, 1, taunt="Defensive"),
    "RD16-N21": _official_enemy("독이끼", "Normal", 2, 14, 4, 0, effectId=ENEMY_EFFECT_PREFIX + "N21"),
    "RD16-N22": _official_enemy("이끼 덩굴", "Normal", 2, 16, 7, 1),
    "RD16-N23": _official_enemy("가시 늑대", "Normal", 2, 19, 8, 0, combatSpawnLimit=1),
    "RD16-N31": _official_enemy("성소 망령", "Normal", 3, 17, 4, 0, effectId=ENEMY_EFFECT_PREFIX + "N31"),
    "RD16-N32": _official_enemy("속박 수도사", "Normal", 3, 19, 7, 1, effectId=ENEMY_EFFECT_PREFIX + "N32"),
    "RD16-N33": _official_enemy("저주 종", "Normal", 3, 14, 8, 0, fieldConcurrentLimit=1),
    "RD16-N41": _official_enemy("타락 기사", "Normal", 4, 20, 8, 1),
    "RD16-N42": _official_enemy("사슬 사제", "Normal", 4, 18, 4, 0, effectId=ENEMY_EFFECT_PREFIX + "N42"),
    "RD16-N43": _official_enemy("성전 파수", "Normal", 4, 23, 10, 0, combatSpawnLimit=1),
    "RD16-N51": _official_enemy("심연 감시", "Normal", 5, 23, 7, 1),
    "RD16-N52": _official_enemy("공허 발톱", "Normal", 5, 20, 8, 0, combatSpawnLimit=1),
    "RD16-N53": _official_enemy("절망 신도", "Normal", 5, 27, 4, 1),
    "RD16-L1": _official_enemy("납골 문지기", "Elite", 1, 16, 3, 1, taunt="Defensive", summonEnemyId="RD16-N11", **_ELITE_SUMMON),
    "RD16-L2": _official_enemy("독림 추적자", "Elite", 2, 27, 4, 0, 2, effectId=ENEMY_EFFECT_PREFIX + "L2", summonEnemyId="RD16-N21",
                               **_ELITE_SUMMON),
    "RD16-L3": _official_enemy("성소 심부름꾼", "Elite", 3, 24, 7, 1, summonEnemyId="RD16-N33", **_ELITE_SUMMON,
                               curseEffectId="CreateBattleCurse", curseCardId="CUR_001", curseCount=1, curseActionStep=2),
    "RD16-L4": _official_enemy("타락 집행관", "Elite", 4, 30, 9, 1, effectId=ENEMY_L4_EFFECT, summonEnemyId="RD16-N42", **_ELITE_SUMMON),
    "RD16-L5": _official_enemy("심연 사냥꾼", "Elite", 5, 32, 4, 1, 2, summonEnemyId="RD16-N51", **_ELITE_SUMMON),
}


def _enemy_rider(name, status, **extra):
    return dict(dict(displayName=name, kind="ApplyStatus", statusId=status, amount=1,
                     triggerEvent="OnOwnDirectAttack", targetScope="AttackTargetMonster"), **extra)


OFFICIAL_ENEMY_EFFECTS = {
    ENEMY_EFFECT_PREFIX + "N21": _enemy_rider("독이끼 · 직접 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON"),
    ENEMY_EFFECT_PREFIX + "N31": _enemy_rider("성소 망령 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
    ENEMY_EFFECT_PREFIX + "N32": _enemy_rider("속박 수도사 · 직접 공격 대상 아군 몬스터 Bind 1", "STATUS_BIND"),
    ENEMY_EFFECT_PREFIX + "N42": _enemy_rider("사슬 사제 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
    ENEMY_EFFECT_PREFIX + "L2": _enemy_rider("독림 추적자 · 행동의 첫 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON",
                                             sourceFilter="FirstAttackOfAction"),
    # D-3 (A안): 그 직접 공격의 실제 대상(몬스터·플레이어). 생존 대상의 실제 지속 증가만 성공, 전투당 1회, 성공 시 성전 압박.
    ENEMY_L4_EFFECT: _enemy_rider("타락 집행관 · 직접 공격 대상 Vulnerable 1 · 성전 압박", "STATUS_VULNERABLE",
                                  targetScope="DirectAttackTarget", sourceFilter="SurvivingTargetOnly",
                                  successRule="ActualVulnerableDurationIncrease", limitScope="Combat", limitCount=1,
                                  floorEffectId="FD.CRUSADE_PRESSURE"),
}
# D-1: EnemyDef 공식 일반·정예 행 전용 새 필드. 다른 테이블과 보스·기타 EnemyDef 행에는 둘 수 없다.
ENEMY_ONLY_FIELDS = ("attackCount", "summonEnemyId", "summonCount", "summonCombatLimit", "curseEffectId", "curseCount",
                     "curseActionStep", "combatSpawnLimit", "fieldConcurrentLimit")
OFFICIAL_ENEMY_ROW_ONLY_FIELDS = ("taunt", "curseCardId")
# D-1·D-3·IMP-041B FIX-05: 공식 적 효과 전용 어휘 (OnOwnDirectAttack·AttackTargetMonster만 EFF.BOSS.B2_POISON 1건 명시 허용)
BOSS_DOMAIN = "bosses.xlsx"
BOSS_PATTERN_PREFIX = "BP.BOSS."
BOSS_EFFECT_PREFIX = "EFF.BOSS."
BOSS_B2_POISON = BOSS_EFFECT_PREFIX + "B2_POISON"
BOSS_B5_AOE = BOSS_EFFECT_PREFIX + "B5_AOE"

ENEMY_ONLY_VOCABULARY = {
    ("triggerEvent", "OnOwnDirectAttack"): tuple(OFFICIAL_ENEMY_EFFECTS) + (BOSS_B2_POISON,),
    ("targetScope", "AttackTargetMonster"): tuple(k for k, v in OFFICIAL_ENEMY_EFFECTS.items() if v["targetScope"] == "AttackTargetMonster") + (BOSS_B2_POISON,),
    ("sourceFilter", "FirstAttackOfAction"): (ENEMY_EFFECT_PREFIX + "L2",),
    ("successRule", "ActualVulnerableDurationIncrease"): (ENEMY_L4_EFFECT,),
}


def is_enemy_namespace(rid: str) -> bool:
    return isinstance(rid, str) and rid.startswith(("RD16-N", "RD16-L"))


def enemy_row_errors(rid: str, row: dict, reject_unregistered: bool = True):
    """IMP-041A D-1·D-2·FIX-01~05 (RD-18 §6.12). C# EnemyDataSchema.ValidateEnemyRow와 같은 판정."""
    spec = OFFICIAL_ENEMIES.get(rid)
    if spec is not None:
        for field, expected in spec.items():
            if field not in row or not _same_scalar(row[field], expected):
                yield field, f"공식 일반·정예 적 '{rid}'의 {field}는 {expected}여야 합니다 (RD-16 §5·§6, RD-18 §6.12)."
        for field in sorted(k for k in row if k != "id" and k not in spec):
            if field == "taunt":
                yield field, "이 공식 적은 도발이 없습니다. 도발 Defensive는 RD16-N13·RD16-L1만 가집니다 (RD-16 §5·§6, RD-18 §6.12 D-2)."
            else:
                yield field, f"공식 일반·정예 적 '{rid}'에 승인되지 않은 필드입니다 (RD-18 §6.12 D-1)."
        return
    if reject_unregistered and is_enemy_namespace(rid):
        yield "id", "공식 일반·정예 적 20종에 등록되지 않은 ID입니다 (RD-18 §6.12, RD-18 부록 §3)."
    for field in ENEMY_ONLY_FIELDS + OFFICIAL_ENEMY_ROW_ONLY_FIELDS:
        if field in row:
            yield field, f"{field}는 공식 일반·정예 적(EnemyDef Normal·Elite 20종) 전용 필드입니다 (RD-18 §6.12 D-1·D-2)."


def enemy_field_placement_errors(table: str, row: dict):
    """IMP-041A D-1: 적 전용 새 필드는 EnemyDef 밖 모든 테이블에서 금지 (C# EnemyDataSchema.ValidateFieldPlacement)."""
    if table == "EnemyDef":
        return
    for field in ENEMY_ONLY_FIELDS:
        if field in row:
            yield field, f"{field}는 공식 일반·정예 적(EnemyDef Normal·Elite 20종) 전용 필드입니다 (RD-18 §6.12 D-1)."


def enemy_effect_contract_errors(eid: str, row: dict):
    """IMP-041A D-1·D-3·FIX-06·07 (RD-18 §6.12). C# EnemyDataSchema.ValidateEnemyEffectContract와 같은 판정."""
    for (field, value), owners in ENEMY_ONLY_VOCABULARY.items():
        if row.get(field) == value and eid not in owners:
            yield field, f"{field} {value}는 공식 일반·정예 적 효과 전용입니다 ({', '.join(owners)}, RD-18 §6.12 D-1·D-3)."
    if "floorEffectId" in row and eid != ENEMY_L4_EFFECT:
        yield "floorEffectId", f"floorEffectId는 공식 적 효과 {ENEMY_L4_EFFECT}만 가질 수 있습니다 (성전 압박 연결, RD-16 §11, RD-18 §6.12 D-3)."
    if not eid.startswith(ENEMY_EFFECT_PREFIX):
        return
    spec = OFFICIAL_ENEMY_EFFECTS.get(eid)
    if spec is None:
        yield "id", "공식 적 효과 6종에 등록되지 않은 ID입니다 (RD-18 §6.12)."
        return
    for field, expected in spec.items():
        if field not in row or not _same_scalar(row[field], expected):
            yield field, f"공식 적 효과 '{eid}'의 {field}는 {expected}여야 합니다 (RD-16 §6·§11, RD-18 §6.12)."
    for field in sorted(k for k in row if k != "id" and k not in spec):
        yield field, f"공식 적 효과 '{eid}'에 승인되지 않은 필드입니다 (RD-18 §6.12)."


def enemy_effect_reference_errors(table: str, row: dict):
    """IMP-041A D-1: 적 효과 EFF.ENE.*는 EnemyDef만 참조한다 (C# EnemyDataSchema.ValidateEnemyEffectReferences)."""
    if table == "EnemyDef":
        return
    refs = []
    if isinstance(row.get("effectId"), str):
        refs.append(("effectId", row["effectId"]))
    if isinstance(row.get("effectIds"), list):
        refs += [(f"effectIds[{i}]", x) for i, x in enumerate(row["effectIds"]) if isinstance(x, str)]
    if table == "BossPatternDef" and isinstance(row.get("phase2EffectId"), str):
        refs.append(("phase2EffectId", row["phase2EffectId"]))
    for field, eid in refs:
        if eid.startswith(ENEMY_EFFECT_PREFIX):
            yield field, f"적 효과 '{eid}'는 EnemyDef만 참조할 수 있습니다 (RD-18 §6.12 D-1)."


# ---------- RD-18 §6.13 (IMP-041B 사용자 승인 D-1~D-4, FIX-01~09, PM-01~06): 공식 보스 5종·패턴 5종·효과 2종 ----------
# C# BossPatternDataSchema와 1:1 동치 판정이다. 실제 보스 전투 실행과 BossStep 변환은 BOSS-RT-01~05 책임이다.
OFFICIAL_BOSS_ENEMIES = {
    "RD16-B1": {"displayName": "묘지 파수꾼", "kind": "Boss", "floor": 1, "hp": 28, "atk": 3, "def": 1},
    "RD16-B2": {"displayName": "독림의 어미", "kind": "Boss", "floor": 2, "hp": 35, "atk": 8, "def": 1},
    "RD16-B3": {"displayName": "성소의 저주술사", "kind": "Boss", "floor": 3, "hp": 40, "atk": 9, "def": 1},
    "RD16-B4": {"displayName": "타락한 심판관", "kind": "Boss", "floor": 4, "hp": 46, "atk": 10, "def": 1},
    "RD16-B5": {"displayName": "심연의 왕", "kind": "Boss", "floor": 5, "hp": 55, "atk": 10, "def": 1},
}

OFFICIAL_BOSS_EFFECTS = {
    BOSS_B2_POISON: {
        "displayName": "독림의 어미 · 직접 공격 대상 아군 몬스터 Poison 2",
        "kind": "ApplyStatus", "amount": 2, "statusId": "STATUS_POISON",
        "triggerEvent": "OnOwnDirectAttack", "targetScope": "AttackTargetMonster",
    },
    BOSS_B5_AOE: {
        "displayName": "심연의 왕 · 페이즈별 전체 광역 피해 4",
        "kind": "Damage", "amount": 4,
        "triggerEvent": "BossPhaseAoEAction",
        "targetScope": "LivingAlliesAndPlayerInSpawnOrder",
        "sourceFilter": "EnemyAreaDamageNoCounter",
    },
}

BOSS_ONLY_VOCABULARY = {
    ("triggerEvent", "BossPhaseAoEAction"): BOSS_B5_AOE,
    ("targetScope", "LivingAlliesAndPlayerInSpawnOrder"): BOSS_B5_AOE,
    ("sourceFilter", "EnemyAreaDamageNoCounter"): BOSS_B5_AOE,
}

BOSS_OFFICIAL_CYCLE_ONLY_TOP_FIELDS = (
    "postStepsRepeat", "recoveryRule", "phaseMode",
    "phaseTransitionHpThreshold", "phaseHandlerId",
    "phase2EffectId", "phase2ActionClass", "phase2RangeType", "phase2ReplacePolicy",
    "steps",
)
BOSS_TWO_PHASE_FIELDS = {
    "phaseTransitionCount", "phaseTransitionHpThreshold", "phaseHandlerId",
    "phase2EffectId", "phase2ActionClass", "phase2RangeType", "phase2ReplacePolicy",
}
BOSS_LEGACY_TOP_ACTION_FIELDS = ("effectId", "actionClass", "rangeType", "curseCardId")
BOSS_FORBIDDEN_NESTED_FIELDS = set(ENEMY_ONLY_FIELDS) | {
    "effectIds", "taunt", "note", "keywords", "keyword", "isAoe", "rangeClass",
    "healTarget", "targetKind", "target", "healScope", "targetScope",
    "companionEffectId", "secondaryEffectId", "bonusEffectId", "rewardEffectId",
}
BOSS_ALLOWED_STEP_KEYS = {
    "BasicAttack": {"step", "stepKind", "actionClass"},
    "DirectAttackWithEffect": {"step", "stepKind", "actionClass", "effectId"},
    "Summon": {"step", "stepKind", "actionClass", "spawnEnemyId", "spawnCount", "spawnCombatLimit"},
    "CreateCurse": {"step", "stepKind", "actionClass", "handlerId", "curseCardId", "createCount", "curseDestination", "curseBattleSafetyCap"},
    "ExecuteAttack": {"step", "stepKind", "actionClass", "handlerId", "executeThresholdNum", "executeThresholdDen", "executeEligibleTarget", "executeFallbackAction"},
    "PhaseAoE": {"step", "stepKind", "actionClass", "rangeType", "effectId", "requiredPhase", "discardIfPhasePassed"},
}


def _boss_steps_spec(custom):
    out = {}
    for s in range(1, 11):
        out[s] = custom(s) or {"step": s, "stepKind": "BasicAttack", "actionClass": "DirectAttack"}
    return out


def _bp_poison(s):
    return {"step": s, "stepKind": "DirectAttackWithEffect", "actionClass": "DirectAttack", "effectId": BOSS_B2_POISON}


def _bp_summon(s, spawn):
    return {"step": s, "stepKind": "Summon", "actionClass": "Summon", "spawnEnemyId": spawn, "spawnCount": 1, "spawnCombatLimit": 1}


def _bp_curse(s):
    return {"step": s, "stepKind": "CreateCurse", "actionClass": "OtherSpecial", "handlerId": "CreateBattleCurse",
            "curseCardId": "CUR_001", "createCount": 1, "curseDestination": "DiscardPile", "curseBattleSafetyCap": 3}


def _bp_exec(s):
    return {"step": s, "stepKind": "ExecuteAttack", "actionClass": "DirectAttack", "handlerId": "Execute",
            "executeThresholdNum": 1, "executeThresholdDen": 2, "executeEligibleTarget": "AllyMonsterOnly", "executeFallbackAction": "BasicAttack"}


def _bp_aoe(s):
    return {"step": s, "stepKind": "PhaseAoE", "actionClass": "AllAoE", "rangeType": "AllAoE",
            "effectId": BOSS_B5_AOE, "requiredPhase": 1, "discardIfPhasePassed": True}


OFFICIAL_BOSS_PATTERNS = {
    "BP.BOSS.B1": {"displayName": "묘지 파수꾼 패턴", "bossId": "RD16-B1", "floor": 1, "twoPhase": False,
                   "steps": _boss_steps_spec(lambda s: _bp_summon(5, "RD16-N13") if s == 5 else None)},
    "BP.BOSS.B2": {"displayName": "독림의 어미 패턴", "bossId": "RD16-B2", "floor": 2, "twoPhase": False,
                   "steps": _boss_steps_spec(lambda s: _bp_poison(s) if s in (1, 3) else (_bp_summon(5, "RD16-N21") if s == 5 else None))},
    "BP.BOSS.B3": {"displayName": "성소의 저주술사 패턴", "bossId": "RD16-B3", "floor": 3, "twoPhase": False,
                   "steps": _boss_steps_spec(lambda s: _bp_curse(s) if s in (2, 4) else (_bp_summon(5, "RD16-N31") if s == 5 else None))},
    "BP.BOSS.B4": {"displayName": "타락한 심판관 패턴", "bossId": "RD16-B4", "floor": 4, "twoPhase": False,
                   "steps": _boss_steps_spec(lambda s: _bp_exec(s) if s in (3, 6, 9) else (_bp_summon(5, "RD16-N42") if s == 5 else None))},
    "BP.BOSS.B5": {"displayName": "심연의 왕 패턴", "bossId": "RD16-B5", "floor": 5, "twoPhase": True,
                   "steps": _boss_steps_spec(lambda s: _bp_aoe(4) if s == 4 else (_bp_summon(6, "RD16-N51") if s == 6 else None))},
}


def _boss_try_strict_int(v):
    """PM-01: C# BossPatternDataSchema.TryReadStrictInt와 1:1 동치 (int 및 유한 정수값 float 1.0 허용; bool/1.5/str/None/list/dict 거부)."""
    if isinstance(v, bool) or v is None:
        return None
    if isinstance(v, int):
        return v if -2147483648 <= v <= 2147483647 else None
    if isinstance(v, float) and v == v and v not in (float("inf"), float("-inf")) and v.is_integer():
        iv = int(v)
        return iv if -2147483648 <= iv <= 2147483647 else None
    return None


def _boss_same_expected(raw, expected) -> bool:
    if isinstance(expected, bool):
        return type(raw) is bool and raw is expected
    if isinstance(expected, int):
        iv = _boss_try_strict_int(raw)
        return iv is not None and iv == expected
    if isinstance(expected, str):
        return isinstance(raw, str) and raw == expected
    return False


def boss_enemy_row_errors(rid: str, row: dict, reject_unregistered: bool = True):
    spec = OFFICIAL_BOSS_ENEMIES.get(rid)
    if spec is not None:
        for field, expected in spec.items():
            if field not in row or not _boss_same_expected(row[field], expected):
                yield field, f"공식 보스 '{rid}'의 {field}는 {expected}여야 합니다 (RD-16 §7, RD-18 §6.13)."
        for field in sorted(k for k in row if k != "id" and k not in spec):
            yield field, f"공식 보스 EnemyDef '{rid}'에 허용되지 않은 필드 '{field}'입니다 (RD-18 §6.13)."
        return
    if reject_unregistered and isinstance(rid, str) and rid.startswith("RD16-B"):
        yield "id", "공식 보스 5종(RD16-B1~B5)에 등록되지 않은 ID입니다 (RD-18 §6.13, 부록 §3)."


def boss_field_placement_errors(table: str, row: dict):
    if table == "BossPatternDef":
        return
    for field in BOSS_OFFICIAL_CYCLE_ONLY_TOP_FIELDS:
        if field in row:
            yield field, f"{field}는 BossPatternDef 전용 필드입니다 (RD-18 §6.13)."


def boss_effect_contract_errors(eid: str, row: dict):
    for (field, value), owner in BOSS_ONLY_VOCABULARY.items():
        if row.get(field) == value and eid != owner:
            yield field, f"{field} {value}는 공식 보스 효과 '{owner}' 전용 어휘입니다 (RD-18 §6.13 FIX-05)."
    if not isinstance(eid, str) or not eid.startswith(BOSS_EFFECT_PREFIX):
        return
    spec = OFFICIAL_BOSS_EFFECTS.get(eid)
    if spec is None:
        yield "id", "공식 보스 효과 2종(EFF.BOSS.B2_POISON, EFF.BOSS.B5_AOE)에 등록되지 않은 ID입니다 (RD-18 §6.13)."
        return
    for field, expected in spec.items():
        if field not in row or not _boss_same_expected(row[field], expected):
            yield field, f"공식 보스 효과 '{eid}'의 {field}는 {expected}여야 합니다 (RD-18 §6.13)."
    for field in sorted(k for k in row if k != "id" and k not in spec):
        yield field, f"공식 보스 효과 '{eid}'에 승인되지 않은 필드 '{field}'입니다 (RD-18 §6.13)."


def boss_effect_reference_errors(table: str, row: dict):
    if table == "BossPatternDef":
        top_eff = row.get("effectId")
        if isinstance(top_eff, str) and top_eff.startswith(BOSS_EFFECT_PREFIX):
            yield "effectId", f"공식 보스 효과 '{top_eff}'는 OfficialCycle 패턴의 승인 위치에서만 참조할 수 있습니다 (RD-18 §6.13 FIX-06)."
        return
    refs = []
    if isinstance(row.get("effectId"), str):
        refs.append(("effectId", row["effectId"]))
    if isinstance(row.get("effectIds"), list):
        refs += [(f"effectIds[{i}]", x) for i, x in enumerate(row["effectIds"]) if isinstance(x, str)]
    for field, eid in refs:
        if eid.startswith(BOSS_EFFECT_PREFIX):
            yield field, f"보스 효과 '{eid}'는 BossPatternDef만 참조할 수 있습니다 (RD-18 §6.13 FIX-06)."


def boss_pattern_row_errors(pid: str, row: dict, reject_unregistered: bool = True):
    refs: list[tuple[str, str, str]] = []
    errs: list[tuple[str, str]] = []
    is_official = (
        pid in OFFICIAL_BOSS_PATTERNS
        or (isinstance(pid, str) and pid.startswith(BOSS_PATTERN_PREFIX))
        or row.get("kind") == "OfficialCycle"
        or "steps" in row
    )
    if not is_official:
        for field in BOSS_OFFICIAL_CYCLE_ONLY_TOP_FIELDS:
            if field in row:
                errs.append((field, f"레거시 Cycle BossPatternDef에는 OfficialCycle 필드 '{field}'를 혼용할 수 없습니다 (RD-18 §6.13 FIX-02)."))
        return refs, errs

    spec = OFFICIAL_BOSS_PATTERNS.get(pid)
    if spec is None and (reject_unregistered or (isinstance(pid, str) and pid.startswith(BOSS_PATTERN_PREFIX))):
        errs.append(("id", "공식 보스 패턴 5종(BP.BOSS.B1~B5)에 등록되지 않은 ID입니다 (RD-18 §6.13 FIX-01)."))

    for forbidden in BOSS_LEGACY_TOP_ACTION_FIELDS:
        if forbidden in row:
            errs.append((forbidden, f"OfficialCycle BossPatternDef는 최상위 '{forbidden}'를 둘 수 없습니다 (RD-18 §6.13 FIX-02)."))

    two_phase = spec["twoPhase"] if spec is not None else (row.get("phaseMode") == "TwoPhase")
    allowed_top = {"id", "displayName", "kind", "bossId", "floor", "postStepsRepeat", "recoveryRule", "phaseMode", "steps"}
    if two_phase:
        allowed_top |= BOSS_TWO_PHASE_FIELDS
    for col in sorted(k for k in row if k not in allowed_top and k not in BOSS_LEGACY_TOP_ACTION_FIELDS):
        if col in BOSS_TWO_PHASE_FIELDS:
            errs.append((col, f"SinglePhase 보스 패턴 '{pid}'에는 페이즈 전환/phase2 필드 '{col}'를 둘 수 없습니다 (RD-18 §6.13 FIX-03)."))
        else:
            errs.append((col, f"공식 보스 패턴 '{pid}'에 승인되지 않은 최상위 필드 '{col}'입니다 (RD-18 §6.13 FIX-02)."))

    def chk_str(field: str, expected: str | None = None):
        if field not in row:
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}가 누락되었습니다 (RD-18 §6.13)."))
            return None
        v = row[field]
        if not isinstance(v, str) or not v.strip():
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}는 비어 있지 않은 문자열이어야 합니다 (RD-18 §6.13)."))
            return None
        if expected is not None and v != expected:
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}는 '{expected}'여야 합니다 (실제: '{v}', RD-18 §6.13)."))
        return v

    def chk_int(field: str, expected: int | None, lo: int, hi: int):
        if field not in row:
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}가 누락되었습니다 (RD-18 §6.13)."))
            return -1
        iv = _boss_try_strict_int(row[field])
        if iv is None:
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}는 정수여야 합니다 (PM-01, RD-18 §6.13)."))
            return -1
        if not (lo <= iv <= hi) or (expected is not None and iv != expected):
            errs.append((field, f"공식 보스 패턴 '{pid}'의 {field}는 {expected if expected is not None else f'{lo}..{hi}'}여야 합니다 (실제: {iv}, RD-18 §6.13)."))
        return iv

    chk_str("displayName", spec["displayName"] if spec else None)
    chk_str("kind", "OfficialCycle")
    boss_id = chk_str("bossId", spec["bossId"] if spec else None)
    if boss_id:
        refs.append(("bossId", boss_id, "Enemy"))
    declared_floor = chk_int("floor", spec["floor"] if spec else None, 1, 5)
    chk_str("postStepsRepeat", "BasicAttack")
    chk_str("recoveryRule", "UndoOnZeroExecution")
    chk_str("phaseMode", "TwoPhase" if two_phase else "SinglePhase")

    if two_phase:
        chk_int("phaseTransitionCount", 1, 1, 1)
        chk_int("phaseTransitionHpThreshold", 25, 1, 49)
        ph = chk_str("phaseHandlerId", "BossPhase")
        if ph and ph not in APPROVED_HANDLERS:
            errs.append(("phaseHandlerId", f"승인되지 않은 HandlerId '{ph}'입니다 (RD-18 §6.13)."))
        p2_eff = chk_str("phase2EffectId", BOSS_B5_AOE)
        if p2_eff:
            if p2_eff in APPROVED_HANDLERS:
                errs.append(("phase2EffectId", "phase2EffectId에는 HandlerId를 넣을 수 없습니다 (RD-18 §6.13 FIX-05)."))
            else:
                if spec is None and p2_eff.startswith(BOSS_EFFECT_PREFIX):
                    errs.append(("phase2EffectId", f"비공식 보스 패턴 '{pid}'는 공식 보스 효과 '{p2_eff}'를 참조할 수 없습니다 (RD-18 §6.13 FIX-06)."))
                refs.append(("phase2EffectId", p2_eff, "Effect"))
        p2_ac = chk_str("phase2ActionClass", "AllAoE")
        p2_rt = chk_str("phase2RangeType", "AllAoE")
        chk_str("phase2ReplacePolicy", "NextBasicAttackKeepAfterFixedSteps")
        if (p2_ac == "AllAoE" or p2_rt == "AllAoE") and 1 <= declared_floor <= 2:
            errs.append(("phase2RangeType", "1~2층 보스 패턴에는 전체 광역(AllAoE)을 둘 수 없습니다 (F89 / RD-18 §6.13)."))

    if "steps" not in row:
        errs.append(("steps", f"공식 보스 패턴 '{pid}'는 10단계 steps 배열이 필수입니다 (RD-18 §6.13 FIX-02)."))
        return refs, errs
    steps = row["steps"]
    if not isinstance(steps, list):
        errs.append(("steps", "steps는 JSON 객체 배열이어야 합니다 (RD-18 §6.13 FIX-02)."))
        return refs, errs
    if len(steps) != 10:
        errs.append(("steps", f"공식 보스 패턴 steps 길이는 정확히 10이어야 합니다 (실제: {len(steps)}, RD-18 §6.13 FIX-02)."))

    for i, item in enumerate(steps):
        prefix = f"steps[{i}]"
        if not isinstance(item, dict):
            errs.append((prefix, f"{prefix}는 JSON 객체여야 합니다 (RD-18 §6.13 FIX-02)."))
            continue
        exp_step_num = i + 1
        if "step" not in item:
            errs.append((f"{prefix}.step", f"{prefix}.step이 누락되었습니다 (기대: {exp_step_num})."))
        else:
            sn = _boss_try_strict_int(item["step"])
            if sn is None:
                errs.append((f"{prefix}.step", f"{prefix}.step은 정수여야 합니다 (PM-01, RD-18 §6.13)."))
            elif not (1 <= sn <= 10) or sn != exp_step_num:
                errs.append((f"{prefix}.step", f"{prefix}.step은 배열 순서({exp_step_num})와 일치하는 1..10 정수여야 합니다 (실제: {sn})."))
        for k in sorted(item):
            if k in BOSS_FORBIDDEN_NESTED_FIELDS:
                errs.append((f"{prefix}.{k}", f"중첩 단계에서 금지 필드 '{k}' 우회는 허용되지 않습니다 (RD-18 §6.13 FIX-04·06)."))
        sk = item.get("stepKind")
        if not isinstance(sk, str) or not sk.strip():
            errs.append((f"{prefix}.stepKind", f"{prefix}.stepKind는 비어 있지 않은 문자열이어야 합니다."))
            continue
        allowed_keys = BOSS_ALLOWED_STEP_KEYS.get(sk)
        if allowed_keys is None:
            errs.append((f"{prefix}.stepKind", f"허용되지 않은 stepKind '{sk}'입니다 (RD-18 §6.13 FIX-02)."))
            continue
        for k in sorted(item):
            if k not in BOSS_FORBIDDEN_NESTED_FIELDS and k not in allowed_keys:
                errs.append((f"{prefix}.{k}", f"stepKind '{sk}'에 허용되지 않은 중첩 필드 '{k}'입니다 (RD-18 §6.13 FIX-02)."))
        if (item.get("actionClass") == "AllAoE" or item.get("rangeType") == "AllAoE") and 1 <= declared_floor <= 2:
            errs.append((f"{prefix}.rangeType", "1~2층 보스 단계에는 전체 광역(AllAoE)을 둘 수 없습니다 (F89 / RD-18 §6.13)."))
        if sk in ("DirectAttackWithEffect", "PhaseAoE") and "effectId" in item:
            eff_id = item["effectId"]
            if not isinstance(eff_id, str) or not eff_id.strip():
                errs.append((f"{prefix}.effectId", f"{prefix}.effectId는 비어 있지 않은 EffectDef ID 문자열이어야 합니다."))
            elif eff_id in APPROVED_HANDLERS:
                errs.append((f"{prefix}.effectId", f"{prefix}.effectId에는 HandlerId '{eff_id}'를 넣을 수 없습니다 (RD-18 §6.13 FIX-05)."))
            else:
                if eff_id.startswith(ENEMY_EFFECT_PREFIX):
                    errs.append((f"{prefix}.effectId", f"적 효과 '{eff_id}'는 BossPatternDef 단계에서 참조할 수 없습니다 (RD-18 §6.12·§6.13)."))
                elif not eff_id.startswith(BOSS_EFFECT_PREFIX):
                    errs.append((f"{prefix}.effectId", f"타 도메인 효과 '{eff_id}'는 공식 보스 패턴 단계에서 참조할 수 없습니다 (EFF.BOSS.* 전용, RD-18 §6.13 FIX-06)."))
                elif spec is None:
                    errs.append((f"{prefix}.effectId", f"비공식 보스 패턴 '{pid}'는 공식 보스 효과 '{eff_id}'를 참조할 수 없습니다 (RD-18 §6.13 FIX-06)."))
                refs.append((f"{prefix}.effectId", eff_id, "Effect"))
        if sk in ("CreateCurse", "ExecuteAttack") and "handlerId" in item:
            hid = item["handlerId"]
            if not isinstance(hid, str) or not hid.strip():
                errs.append((f"{prefix}.handlerId", f"{prefix}.handlerId는 승인 HandlerId 문자열이어야 합니다."))
            elif hid not in APPROVED_HANDLERS:
                errs.append((f"{prefix}.handlerId", f"승인되지 않은 HandlerId '{hid}'입니다 (RD-18 §6.13 FIX-06)."))
        if sk == "Summon" and "spawnEnemyId" in item:
            sp = item["spawnEnemyId"]
            if not isinstance(sp, str) or not sp.strip():
                errs.append((f"{prefix}.spawnEnemyId", f"{prefix}.spawnEnemyId는 비어 있지 않은 EnemyDef ID 문자열이어야 합니다."))
            else:
                refs.append((f"{prefix}.spawnEnemyId", sp, "Enemy"))
        if sk == "CreateCurse" and "curseCardId" in item:
            cid = item["curseCardId"]
            if not isinstance(cid, str) or not cid.strip():
                errs.append((f"{prefix}.curseCardId", f"{prefix}.curseCardId는 비어 있지 않은 문자열이어야 합니다."))
            else:
                refs.append((f"{prefix}.curseCardId", cid, "Card"))
                if cid != "CUR_001":
                    errs.append((f"{prefix}.curseCardId", "전투 생성 저주는 CUR_001만 허용됩니다 (RD-18 §11·§6.13)."))
        if spec is not None and exp_step_num in spec["steps"]:
            exp_obj = spec["steps"][exp_step_num]
            for k, exp_v in exp_obj.items():
                if k == "step":
                    continue
                if k not in item or not _boss_same_expected(item[k], exp_v):
                    errs.append((f"{prefix}.{k}", f"공식 보스 패턴 '{pid}' {exp_step_num}단계의 {k}는 {exp_v}여야 합니다 (RD-18 §6.13)."))

    return refs, errs


# ---------- RD-18 §6.14 (IMP-041C): 공식 전투 인카운터 EncounterDef 25종 ----------
# C# EncounterDataSchema와 1:1 (PM-05). enemyIds = 명시적 초기 활성 배치, queueEnemyIds = 명시적 초기 대기열 (D-2a, 이어 붙여 앞 4기 해석 금지).
# Boss 유형은 enemyIds[0] 보스 본체 1기 + 시작 하수인(최대 4), 본체는 칸·A+Q 계산 제외, 보스전 대기열 금지 (D-1).
# combatSpawnLimit = 활성+대기 등장 수, fieldConcurrentLimit = 활성 등장 수만 (D-3). 실제 전투 초기화는 ENC-RT-A 범위다.
ENCOUNTER_DOMAIN = "encounters.xlsx"
ENC_STRUCT_TAG = "RD-04"
ENC_EXACT_TAG = "공식 인카운터"
ENC_MAX_SLOTS = 4
ENC_MAX_FORMATION = 10
ENC_FIELDS = ("id", "displayName", "kind", "floor", "enemyIds", "queueEnemyIds")


def _enc_ids(csv: str) -> list[str]:
    return [f"RD16-{x}" for x in csv.split(",")] if csv else []


def _enc_spec(name: str, kind: str, floor: int, active: str, queue: str = "") -> dict:
    return {"displayName": name, "kind": kind, "floor": floor, "enemyIds": _enc_ids(active), "queueEnemyIds": _enc_ids(queue)}


# RD-16 §5 = RD-18 부록 §4. 표시명 규칙 "{층}층 일반 {번호}"·"{층}층 정예"·"{층}층 보스" (EXEC-01 확정).
OFFICIAL_ENCOUNTERS = {
    "ENC.F1.N1": _enc_spec("1층 일반 1", "Normal", 1, "N11"),
    "ENC.F1.N2": _enc_spec("1층 일반 2", "Normal", 1, "N12"),
    "ENC.F1.N3": _enc_spec("1층 일반 3", "Normal", 1, "N11,N11"),
    "ENC.F1.E1": _enc_spec("1층 정예", "Elite", 1, "L1,N13", "N11"),
    "ENC.F1.B1": _enc_spec("1층 보스", "Boss", 1, "B1,N13"),
    "ENC.F2.N1": _enc_spec("2층 일반 1", "Normal", 2, "N21"),
    "ENC.F2.N2": _enc_spec("2층 일반 2", "Normal", 2, "N21,N22"),
    "ENC.F2.N3": _enc_spec("2층 일반 3", "Normal", 2, "N23,N22", "N21,N21"),
    "ENC.F2.E1": _enc_spec("2층 정예", "Elite", 2, "L2,N21", "N22"),
    "ENC.F2.B1": _enc_spec("2층 보스", "Boss", 2, "B2,N21"),
    "ENC.F3.N1": _enc_spec("3층 일반 1", "Normal", 3, "N31,N33"),
    "ENC.F3.N2": _enc_spec("3층 일반 2", "Normal", 3, "N32,N31", "N33,N31"),
    "ENC.F3.N3": _enc_spec("3층 일반 3", "Normal", 3, "N33,N32", "N31,N31"),
    "ENC.F3.E1": _enc_spec("3층 정예", "Elite", 3, "L3,N32", "N31"),
    "ENC.F3.B1": _enc_spec("3층 보스", "Boss", 3, "B3,N31,N33"),
    "ENC.F4.N1": _enc_spec("4층 일반 1", "Normal", 4, "N42,N41"),
    "ENC.F4.N2": _enc_spec("4층 일반 2", "Normal", 4, "N43,N42", "N41,N42"),
    "ENC.F4.N3": _enc_spec("4층 일반 3", "Normal", 4, "N41,N43", "N42,N41"),
    "ENC.F4.E1": _enc_spec("4층 정예", "Elite", 4, "L4,N41", "N42"),
    "ENC.F4.B1": _enc_spec("4층 보스", "Boss", 4, "B4,N42,N43"),
    "ENC.F5.N1": _enc_spec("5층 일반 1", "Normal", 5, "N51,N53"),
    "ENC.F5.N2": _enc_spec("5층 일반 2", "Normal", 5, "N52,N51", "N53,N51"),
    "ENC.F5.N3": _enc_spec("5층 일반 3", "Normal", 5, "N53,N52", "N51,N53"),
    "ENC.F5.E1": _enc_spec("5층 정예", "Elite", 5, "L5,N51", "N53"),
    "ENC.F5.B1": _enc_spec("5층 보스", "Boss", 5, "B5,N51,N52"),
}


def _enc_describe(v) -> str:
    if v is None:
        return "null"
    if isinstance(v, bool):
        return "true" if v else "false"
    if isinstance(v, list):
        return "[" + ", ".join(_enc_describe(x) for x in v) + "]"
    return str(v)


def _enc_read_ids(row: dict, field: str, require_non_empty: bool, errs: list):
    """C# EncounterDataSchema.TryReadIdArray와 같은 판정: 누락/null·비배열·빈 배열(enemyIds)·비문자열/빈 원소 거부, 묵시적 변환 없음."""
    raw = row.get(field)
    if raw is None:
        errs.append((field, f"필수 배열 필드 '{field}'가 누락되었습니다."))
        return None
    if not isinstance(raw, list):
        errs.append((field, f"필드 '{field}'는 배열이어야 합니다 (실제: {_enc_describe(raw)})."))
        return None
    if require_non_empty and not raw:
        errs.append((field, f"배열 필드 '{field}'는 비어 있을 수 없습니다."))
        return None
    out, ok = [], True
    for i, item in enumerate(raw):
        if not isinstance(item, str):
            errs.append((f"{field}[{i}]", f"배열 요소는 문자열이어야 합니다 (실제: {_enc_describe(item)})."))
            ok = False
        elif not item.strip():
            errs.append((f"{field}[{i}]", "배열 요소 ID가 비어 있습니다."))
            ok = False
        else:
            out.append(item)
    return out if ok else None


def _enc_limit(enemy: dict | None, field: str):
    if enemy is None:
        return None
    v = _boss_try_strict_int(enemy.get(field))
    return v if v is not None and v >= 1 else None


def encounter_composition_errors(kind, active: list[str], queue: list[str], enemy_row_of) -> list:
    """FIX-03·FIX-04 (D-1·D-2a·D-3): 편성 구조와 생성 제한. 모든 문맥 공통, 정확값 검사와 독립 (PM-02)."""
    errs: list = []
    boss_fight = kind == "Boss"
    slots = len(active) - 1 if boss_fight else len(active)
    if slots > ENC_MAX_SLOTS:
        errs.append(("enemyIds", f"보스 시작 하수인은 하수인 칸 {ENC_MAX_SLOTS}을 초과할 수 없습니다 (보스 본체 제외, D-1, RD-04 RD04-B02, RD-18 §9)."
                     if boss_fight else f"초기 전장 적 수는 동시 상한 {ENC_MAX_SLOTS}을 초과할 수 없습니다 (RD-04 RD04-Q03, RD-18 §9)."))
    if boss_fight and queue:
        errs.append(("queueEnemyIds", "보스전에는 적 대기열이 없습니다 (D-1, RD-04 RD04-Q01)."))
    if not boss_fight and len(active) + len(queue) > ENC_MAX_FORMATION:
        errs.append(("queueEnemyIds", f"일반·정예 편성(초기 활성 + 대기)은 {ENC_MAX_FORMATION}기를 초과할 수 없습니다 (D-2a, RD-04 RD04-Q02·Q10)."))

    def kind_of(eid):
        enemy = enemy_row_of(eid)
        return enemy.get("kind") if enemy is not None else None

    elites, all_known = 0, True
    for i, eid in enumerate(active):
        k = kind_of(eid)
        if k is None:
            all_known = False
            continue
        if k == "Elite":
            elites += 1
        if boss_fight:
            if i == 0:
                if k != "Boss":
                    errs.append(("enemyIds[0]", f"보스 전투의 enemyIds[0]은 보스 본체(Boss 종류 EnemyDef)여야 합니다 (실제: {k}, D-1, RD-04 RD04-B01)."))
            elif k == "Boss":
                errs.append((f"enemyIds[{i}]", "보스 본체는 enemyIds[0]의 정확히 1기여야 합니다 (D-1, RD-04 RD04-I01)."))
            elif k != "Normal":
                errs.append((f"enemyIds[{i}]", f"보스 시작 하수인은 일반 적이어야 합니다 (실제: {k}, RD-04 RD04-B02, RD-18 §9)."))
        elif k == "Boss":
            errs.append((f"enemyIds[{i}]", "일반·정예 전투에는 보스를 둘 수 없습니다 (D-1, RD-04 RD04-B01)."))
        elif k == "Elite" and kind == "Normal":
            errs.append((f"enemyIds[{i}]", "일반 전투에는 정예 적을 둘 수 없습니다 (RD-04 §6, RD-16 §5)."))
    for i, eid in enumerate(queue):
        k = kind_of(eid)
        if k is None:
            all_known = False
            continue
        if k == "Elite":
            elites += 1
        if k == "Boss":
            errs.append((f"queueEnemyIds[{i}]", "적 대기열에는 보스를 둘 수 없습니다 (D-1, RD-04 RD04-Q01·RD04-B01)."))
        elif k == "Elite" and kind == "Normal":
            errs.append((f"queueEnemyIds[{i}]", "일반 전투에는 정예 적을 둘 수 없습니다 (RD-04 §6, RD-16 §5)."))
    if kind == "Elite" and all_known and elites == 0:
        errs.append(("enemyIds", "정예 전투에는 정예 적이 있어야 합니다 (RD-04 §6, RD-16 §5)."))

    combat_seen: dict = {}
    field_seen: dict = {}
    for field, ids, on_field in (("enemyIds", active, True), ("queueEnemyIds", queue, False)):
        for i, eid in enumerate(ids):
            enemy = enemy_row_of(eid)
            if enemy is None:
                continue
            combat_seen[eid] = combat_seen.get(eid, 0) + 1
            limit = _enc_limit(enemy, "combatSpawnLimit")
            if limit is not None and combat_seen[eid] == limit + 1:
                errs.append((f"{field}[{i}]", f"'{eid}'의 combatSpawnLimit {limit}을 초기 활성 + 대기 등장 수가 초과합니다 (D-3, RD-04 §6, RD-16 §5)."))
            if not on_field:
                continue
            field_seen[eid] = field_seen.get(eid, 0) + 1
            limit = _enc_limit(enemy, "fieldConcurrentLimit")
            if limit is not None and field_seen[eid] == limit + 1:
                errs.append((f"{field}[{i}]", f"'{eid}'의 fieldConcurrentLimit {limit}을 초기 활성 전장 등장 수가 초과합니다 (대기열 제외, D-3, RD-04 §6, RD-16 §5)."))
    return errs


def encounter_row_errors(rid: str, row: dict, enemy_row_of=lambda _eid: None, check_official: bool = True):
    """EncounterDef 한 행 → (enemyIds 또는 None, queueEnemyIds 또는 None, [(field, message)]). C# ValidateEncounterRow와 같은 순서·판정."""
    errs: list = []
    raw_floor = row.get("floor")
    if raw_floor is None:
        errs.append(("floor", "필수 정수 필드 'floor'가 누락되었습니다."))
    else:
        f = _boss_try_strict_int(raw_floor)
        if f is None:
            errs.append(("floor", f"필드 'floor'는 정수여야 합니다 (문자열·소수·불리언 묵시적 변환 금지, 실제: {_enc_describe(raw_floor)})."))
        elif not 1 <= f <= 5:
            errs.append(("floor", f"필드 'floor' 값 {f}가 허용 범위 [1, 5] 밖입니다."))
    active = _enc_read_ids(row, "enemyIds", True, errs)
    has_queue = "queueEnemyIds" in row
    queue = _enc_read_ids(row, "queueEnemyIds", False, errs) if has_queue else []
    if active is not None and queue is not None:
        errs.extend(encounter_composition_errors(row.get("kind"), active, queue, enemy_row_of))
    if check_official:
        errs.extend(_encounter_official_errors(rid, row))
    return active, (queue if has_queue else None), errs


def _encounter_official_errors(rid: str, row: dict) -> list:
    """FIX-05 (D-2b): 공식 25종 행의 필드 집합·값 정확 일치(순서·중복 포함)와 미등록 ID 거부. queueEnemyIds 생략은 빈 대기열과 같다."""
    spec = OFFICIAL_ENCOUNTERS.get(rid)
    if spec is None:
        return [("id", f"{ENC_EXACT_TAG} 25종에 등록되지 않은 ID입니다 (RD-16 §5, RD-18 부록 §4·§6.14).")]
    errs = []
    where = lambda f: f"{ENC_EXACT_TAG} '{rid}'의 {f}"
    v = row.get("displayName")
    if not (isinstance(v, str) and v == spec["displayName"]):
        errs.append(("displayName", f"{where('displayName')}은 '{spec['displayName']}'여야 합니다 (RD-18 §6.14 표시명 규칙)."))
    v = row.get("kind")
    if not (isinstance(v, str) and v == spec["kind"]):
        errs.append(("kind", f"{where('kind')}는 {spec['kind']}여야 합니다 (RD-16 §5, RD-18 부록 §4)."))
    v = _boss_try_strict_int(row.get("floor"))
    if v is None or v != spec["floor"]:
        errs.append(("floor", f"{where('floor')}는 {spec['floor']}여야 합니다 (RD-16 §5, RD-18 부록 §4)."))
    for field in ("enemyIds", "queueEnemyIds"):
        expected = spec[field]
        if field not in row:
            if field == "enemyIds" or expected:
                errs.append((field, f"{where(field)}는 [{', '.join(expected)}]여야 합니다 (순서·중복 포함, RD-16 §5, RD-18 부록 §4)."))
            continue
        raw = row[field]
        same = isinstance(raw, list) and len(raw) == len(expected) and all(isinstance(a, str) and a == b for a, b in zip(raw, expected))
        if not same:
            errs.append((field, f"{where(field)}는 [{', '.join(expected)}]여야 합니다 (순서·중복 포함, RD-16 §5, RD-18 부록 §4)."))
    for field in sorted(k for k in row if k not in ENC_FIELDS):
        errs.append((field, f"{ENC_EXACT_TAG} '{rid}'에 승인되지 않은 필드입니다 (RD-18 §6.14: id·displayName·kind·floor·enemyIds·queueEnemyIds)."))
    return errs


def _all_aoe_peek_int(row: dict, field: str):
    """C# DataSchemaContentRules.TryPeekPositiveInt와 같다 (bool 제외 정수/정수값 float만)."""
    v = row.get(field)
    if isinstance(v, bool) or v is None:
        return None
    if isinstance(v, int):
        return v
    if isinstance(v, float) and v == v and v not in (float("inf"), float("-inf")) and v.is_integer():
        return int(v)
    return None


def _all_aoe_declared_floor(row: dict):
    ac = row.get("actionClass").strip() if isinstance(row.get("actionClass"), str) else None
    rt = row.get("rangeType").strip() if isinstance(row.get("rangeType"), str) else None
    top = ac == "AllAoE" or rt == "AllAoE"
    nested = row.get("phase2ActionClass") == "AllAoE" or row.get("phase2RangeType") == "AllAoE" or (
        isinstance(row.get("steps"), list) and any(
            isinstance(s, dict) and (s.get("actionClass") == "AllAoE" or s.get("rangeType") == "AllAoE") for s in row["steps"]))
    if not (top or nested):
        return None
    f = _all_aoe_peek_int(row, "floor")
    return f if f is not None and 1 <= f <= 5 else None


def all_aoe_placement_errors(table_rows: dict) -> list:
    """F89 / FIX-10A: C# ValidateAllAoEPlacementCrossCheck와 1:1. EncounterDef 실제 배치 층(활성·대기·보스 본체)과 AllAoE 선언 floor 교차 검증.
    ID/표시 이름으로 층을 추정하지 않으며 배치를 확인할 수 없으면 오류다."""
    floors_by_enemy: dict = {}
    for _rid, (_dom, row) in table_rows.get("EncounterDef", {}).items():
        f = _all_aoe_peek_int(row, "floor")
        if f is None or not 1 <= f <= 5:
            continue
        for field in ("enemyIds", "queueEnemyIds"):
            ids = row.get(field)
            if not isinstance(ids, list):
                continue
            for eid in ids:
                if isinstance(eid, str) and eid.strip():
                    floors_by_enemy.setdefault(eid, set()).add(f)
    out = []

    def check(table, rid, placement_id, declared):
        actual = floors_by_enemy.get(placement_id)
        if not actual:
            out.append((table, rid, "floor", "전체 광역(AllAoE)의 실제 배치 층을 EncounterDef에서 확인할 수 없습니다. "
                        f"ID/이름으로 추정하지 않습니다 (F89 / FIX-10A). enemyId={placement_id}"))
            return
        floors = ",".join(str(x) for x in sorted(actual))
        if any(x <= 2 for x in actual):
            out.append((table, rid, "rangeType", f"1~2층 실제 배치에는 전체 광역을 둘 수 없습니다 (F89 / RD-06 §12 / FIX-10A). 배치층=[{floors}]"))
        if declared not in actual:
            out.append((table, rid, "floor", f"AllAoE 선언 floor={declared}가 EncounterDef 실제 배치 층 [{floors}]과 일치하지 않습니다 (F89 / FIX-10A)."))

    for rid, (_dom, row) in table_rows.get("EnemyDef", {}).items():
        declared = _all_aoe_declared_floor(row)
        if declared is not None:
            check("EnemyDef", rid, rid, declared)
    for rid, (_dom, row) in table_rows.get("BossPatternDef", {}).items():
        declared = _all_aoe_declared_floor(row)
        boss = row.get("bossId").strip() if isinstance(row.get("bossId"), str) else ""
        if declared is not None and boss:
            check("BossPatternDef", rid, boss, declared)
    return out


def validate_monster_traits(table_rows: dict, errors: list[str], loaded_domains: set[str]) -> None:
    """선택 희생 범위, 몬스터 도메인 효과의 참조 위치·권한·단일 참조, 비례 피해·전투 상한 위치 (RD-18 §6.3)."""
    cards = table_rows.get("CardDef", {})
    monsters = table_rows.get("AllyMonsterDef", {})
    effects = table_rows.get("EffectDef", {})
    refs: dict[str, list[tuple[str, str, str, str]]] = {}
    for mid, (_, row) in monsters.items():
        for field, eid in monster_effect_fields(row):
            if eid not in APPROVED_HANDLERS:
                refs.setdefault(eid, []).append(("AllyMonsterDef", mid, field, "monster"))
    for cid, (_, row) in cards.items():
        fields = card_effect_fields(row)
        leads = [e for _, e in fields][:1] == ["Sacrifice"]
        for idx, (field, eid) in enumerate(fields):
            if eid not in APPROVED_HANDLERS:
                refs.setdefault(eid, []).append(("CardDef", cid, field, "follow" if leads and idx > 0 else "card"))
    sacrifice_only = {eid for eid, found in refs.items() if any(pos == "follow" for *_, pos in found)}
    sacrifice_only.update(eid for eid, (_, row) in effects.items() if uses_sacrifice_reserved_slot(row))

    # 선택 희생 범위 (SCHEMA-02, RD08-S09)
    for cid, (dom, row) in cards.items():
        where = f"{dom}/CardDef/{cid}"
        leads = isinstance(row.get("effectIds"), list) and row["effectIds"][:1] == ["Sacrifice"]
        has_min, has_max = "sacrificeMin" in row, "sacrificeMax" in row
        if row.get("kind") == "Monster" and leads and not (has_min and has_max):
            errors.append(f"{where}.sacrificeMin: Sacrifice로 시작하는 몬스터 카드는 sacrificeMin·sacrificeMax가 필수입니다 (RD08-S09).")
        if not has_min and not has_max:
            continue
        for field, present in (("sacrificeMin", has_min), ("sacrificeMax", has_max)):
            if not present:
                errors.append(f"{where}.{field}: sacrificeMin과 sacrificeMax는 함께 지정해야 합니다.")
            elif type(row[field]) is not int or row[field] < 0:
                errors.append(f"{where}.{field}: 0 이상 정수여야 합니다.")
        if not leads:
            errors.append(f"{where}.sacrificeMin: 희생 범위는 effectIds[0]이 Sacrifice인 카드만 가질 수 있습니다.")
        if has_sacrifice_range(row) and row["sacrificeMin"] >= 0:
            lo, hi = row["sacrificeMin"], row["sacrificeMax"]
            if lo > hi:
                errors.append(f"{where}.sacrificeMin: sacrificeMin은 sacrificeMax 이하여야 합니다.")
            if hi < 1:
                errors.append(f"{where}.sacrificeMax: 1 이상이어야 합니다.")
            if lo == 0 and row.get("kind") != "Monster":
                errors.append(f"{where}.sacrificeMin: 최소 희생 0은 몬스터 카드만 허용됩니다.")

    # 몬스터 카드의 희생 후속 효과는 그 몬스터 도메인 소유여야 한다 (P-3 연결)
    for cid, (dom, row) in cards.items():
        fields = card_effect_fields(row)
        if row.get("kind") != "Monster" or [e for _, e in fields][:1] != ["Sacrifice"]:
            continue
        owner = resolve_row_owner("AllyMonsterDef", row.get("monsterId") or "")
        for field, eid in fields[1:]:
            if eid not in APPROVED_HANDLERS and (owner is None or resolve_row_owner("EffectDef", eid) != owner):
                errors.append(f"{dom}/CardDef/{cid}.{field}: 몬스터 카드의 희생 후속 효과 '{eid}'는 그 몬스터 도메인({owner}) 소유여야 합니다.")

    for eid, found in refs.items():
        owner = resolve_row_owner("EffectDef", eid)
        for table, src_id, field, pos in found:
            src_dom, src_row = (monsters if table == "AllyMonsterDef" else cards)[src_id]
            where = f"{src_dom}/{table}/{src_id}.{field}"
            class_id = src_row.get("classId")
            if table == "AllyMonsterDef":
                if owner in CLASS_CARD_DOMAINS:
                    errors.append(f"{where}: 클래스 카드 도메인 효과 '{eid}'는 카드만 참조할 수 있습니다.")
                if owner in MONSTER_DOMAIN_CLASSES and class_id != MONSTER_DOMAIN_CLASSES[owner]:
                    errors.append(f"{where}: '{eid}'는 {MONSTER_DOMAIN_CLASSES[owner]} 아군 몬스터만 사용할 수 있습니다.")
                if eid in sacrifice_only:
                    errors.append(f"{where}: 희생 전용 효과 '{eid}'는 아군 몬스터가 참조할 수 없습니다.")
                if eid in effects:
                    for ability in effect_abilities(effects[eid][1]):
                        if class_id not in ABILITY_CLASSES[ability]:
                            errors.append(f"{where}: '{eid}'의 전용 능력 {ability}는 {'/'.join(ABILITY_CLASSES[ability])} 아군만 가질 수 있습니다 (RD-08 §4.1).")
                    if is_revive_trigger_effect(effects[eid][1]) and class_id != "CLASS.HOL":
                        errors.append(f"{where}: 부활 이벤트 수신 트리거 효과 '{eid}'는 CLASS.HOL 아군 몬스터만 참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).")
                    if eid == VALKYRIE_BUNDLE_EFFECT_ID and src_id != VALKYRIE_MONSTER_ID:
                        errors.append(f"{where}: F21 효과 '{VALKYRIE_BUNDLE_EFFECT_ID}'는 공식 발키리({VALKYRIE_MONSTER_ID})만 참조할 수 있습니다 (RD-18 §6.9 FIX-02).")
            else:
                if is_monster_domain(owner):
                    linked = (pos == "follow" and src_row.get("kind") == "Monster"
                              and resolve_row_owner("AllyMonsterDef", src_row.get("monsterId") or "") == owner)
                    if not linked:
                        errors.append(f"{where}: 몬스터 도메인 효과 '{eid}'는 그 도메인 몬스터 소환 카드의 Sacrifice 뒤에서만 참조할 수 있습니다.")
                if eid in effects and is_revive_trigger_effect(effects[eid][1]):
                    errors.append(f"{where}: 부활 이벤트 수신 트리거 효과 '{eid}'는 CLASS.HOL 아군 몬스터만 참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).")
        if eid in effects and is_monster_only_effect(effects[eid][1]):
            for table, src_id, field, pos in found:
                src_dom, src_row = (monsters if table == "AllyMonsterDef" else cards)[src_id]
                where = f"{src_dom}/{table}/{src_id}.{field}"
                if pos != "monster":
                    errors.append(f"{where}: 몬스터 특성 전용 효과 '{eid}'는 같은 클래스 몬스터 도메인의 아군 몬스터만 "
                                  "참조할 수 있습니다 (RD-18 §6.3·§6.5 FIX-05).")
                elif "originalCardCombatLimit" in effects[eid][1] and src_row.get("kind") != "Normal":
                    errors.append(f"{where}: 원본 카드 전투 한도 효과 '{eid}'는 일반(Normal) 몬스터 특성만 될 수 있습니다 (RD-18 §6.3).")
        if is_monster_domain(owner) and len(found) > 1:
            places = ", ".join(f"{t}/{i}.{f}" for t, i, f, _ in found)
            errors.append(f"{owner}/EffectDef/{eid}.references: 몬스터 특성 효과는 한 곳에서만 참조합니다 ({places}).")

    for eid, (dom, row) in effects.items():
        found = refs.get(eid, [])
        owner = resolve_row_owner("EffectDef", eid)
        if is_monster_domain(owner) and MONSTER_CARD_DOMAINS[owner] in loaded_domains and not found:
            errors.append(f"{dom}/EffectDef/{eid}.references: 어디에서도 참조되지 않는 몬스터 특성 효과입니다.")
        if "amountPerSacrifice" in row and any(pos != "follow" for *_, pos in found):
            errors.append(f"{dom}/EffectDef/{eid}.amountPerSacrifice: 카드의 Sacrifice 뒤 효과만 가질 수 있습니다.")
        if is_monster_only_effect(row) and not is_monster_domain(owner):
            field = "originalCardCombatLimit" if "originalCardCombatLimit" in row else "kind"
            errors.append(f"{dom}/EffectDef/{eid}.{field}: 몬스터 특성 전용 효과는 몬스터 도메인이 소유해야 합니다 (RD-18 §6.5 FIX-05).")
        if "entityCombatLimit" in row and (not is_monster_domain(owner) or any(pos != "monster" for *_, pos in found)):
            errors.append(f"{dom}/EffectDef/{eid}.entityCombatLimit: 아군 몬스터가 참조하는 특성 효과만 가질 수 있습니다.")

    # FIX-05 (IMP-040B PM-FIX-01 · IMP-040D D-3): 7개 공식 효과 참조 테이블 중 비몬스터·비카드 5개 테이블에서
    # 몬스터 전용 효과(entityCombatLimit 포함)·몬스터 도메인(EFF.MON.*)·부활 이벤트 수신 트리거 참조를 전면 거부한다.
    for table in ("RelicDef", "NodeBuffDef", "FloorEffectDef", "EnemyDef", "BossPatternDef"):
        for src_id, (src_dom, src_row) in table_rows.get(table, {}).items():
            eid = src_row.get("effectId")
            if not isinstance(eid, str) or not eid.strip():
                continue
            owner = resolve_row_owner("EffectDef", eid)
            has_eff = eid in effects
            if has_eff and (is_monster_only_effect(effects[eid][1]) or "entityCombatLimit" in effects[eid][1]):
                errors.append(
                    f"{src_dom}/{table}/{src_id}.effectId: 몬스터 특성 전용 효과 '{eid}'는 같은 클래스 몬스터 도메인의 아군 몬스터만 "
                    "참조할 수 있습니다 (RD-18 §6.3·§6.5·§6.9 FIX-05)."
                )
            elif is_monster_domain(owner):
                errors.append(
                    f"{src_dom}/{table}/{src_id}.effectId: 몬스터 도메인 효과 '{eid}'는 아군 몬스터(또는 소환 카드의 Sacrifice 뒤)만 "
                    "참조할 수 있습니다 (RD-18 §6.3·§6.9 FIX-05)."
                )
            if has_eff and is_revive_trigger_effect(effects[eid][1]):
                errors.append(
                    f"{src_dom}/{table}/{src_id}.effectId: 부활 이벤트 수신 트리거 효과 '{eid}'는 CLASS.HOL 아군 몬스터만 "
                    "참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2)."
                )


# ---------- RD-18 §6.16 (IMP-043B 사용자 승인 D-01~05, FIX-01~07): 공식 이벤트 EventDef 8종·칸 템플릿 MapSlotTemplate 45칸 ----------
# C# RunEventDataSchema와 같은 판정이다. 이벤트 실행은 기존 Core OfficialEventFlow, 제품 경로 연결은 IMP-044다 (D-04).

RUN_EVENT_DOMAIN = "run-events.xlsx"
RUN_EVENT_EXACT_TAG = "공식 이벤트·칸"
RUN_EVENT_STRUCT_TAG = "RD-18 §6.16"
REST_OR_EVENT_KIND = "RestOrEvent"
FLOOR_TOKEN = "{floor}"
EVENT_FIELDS = ("id", "displayName", "kind", "eligibleFloors", "weight", "choices")
BLOOD_ALTAR_EXTRA_FIELDS = ("nodeBuffPoolId", "option1HpCost")
SLOT_FIELDS = ("id", "displayName", "kind", "floor", "position", "encounterId")

# op → (허용 위치 문자열 C 조건·K 비용·E 효과, {키: 자료형})
EVENT_OPS = {
    "MaxHpAtLeast": ("C", {"value": "PosInt"}),
    "CurrentHpAtLeast": ("C", {"value": "PosInt"}),
    "GoldAtLeast": ("C", {"value": "PosInt"}),
    "RunDeckAtLeast": ("C", {"value": "PosInt"}),
    "ClassCardCandidates": ("C", {"count": "PosInt"}),
    "RelicCandidate": ("C", {"poolId": "Pool"}),
    "NodeBuffCandidate": ("C", {"poolId": "Pool"}),
    "EncounterAvailable": ("C", {"encounterId": "Encounter"}),
    "MaxHpDelta": ("K", {"value": "NegInt"}),
    "CurrentHpLoss": ("KE", {"value": "PosInt"}),
    "GoldPay": ("K", {"value": "PosInt"}),
    "RemoveRunCard": ("K", {"count": "PosInt"}),
    "ClassCardChoice": ("E", {"count": "PosInt", "skippable": "Bool"}),
    "RandomClassCard": ("E", {"count": "PosInt"}),
    "AddCurse": ("E", {"cardId": "Card"}),
    "GainRelic": ("E", {"poolId": "Pool"}),
    "GainNodeBuff": ("E", {"poolId": "Pool"}),
    "GainGold": ("E", {"value": "PosInt", "valueByFloor": "FloorValues"}),
    "HealRequest": ("E", {"value": "PosInt"}),
    "Branch": ("E", {"outcomes": "Outcomes"}),
    "ChooseOne": ("E", {"options": "Options"}),
    "SpecialBattle": ("E", {"encounterId": "Encounter", "victoryEffects": "Effects"}),
}

_LEAVE = {"option": 3, "conditions": [], "costs": [], "effects": []}
_CLASS_CHOICE3 = {"op": "ClassCardChoice", "count": 3, "skippable": True}
_RELIC_NORMAL = "POOL.RELIC.NORMAL"
_NODE_BUFF = "POOL.NODE_BUFF"


def _curse(card_id: str) -> dict:
    return {"op": "AddCurse", "cardId": card_id}


# RD-12 §7.2·RD-21 §18 정본 (FIX-05). C# RunEventDataSchema.OfficialEvents와 같은 값이다.
OFFICIAL_EVENTS = {
    "EVT_DEVIL_PACT": {"displayName": "악마 계약", "kind": "Standard", "eligibleFloors": [1, 2, 3, 4, 5], "weight": 14, "choices": [
        {"option": 1, "conditions": [{"op": "MaxHpAtLeast", "value": 30}, {"op": "ClassCardCandidates", "count": 3}],
         "costs": [{"op": "MaxHpDelta", "value": -8}], "effects": [_CLASS_CHOICE3]},
        {"option": 2, "conditions": [{"op": "RelicCandidate", "poolId": _RELIC_NORMAL}], "costs": [], "effects": [
            {"op": "Branch", "outcomes": [{"weight": 50, "effects": [_curse("CUR_002")]}, {"weight": 50, "effects": [_curse("CUR_004")]}]},
            {"op": "GainRelic", "poolId": _RELIC_NORMAL}]},
        _LEAVE]},
    "EVT_BLOOD_ALTAR": {"displayName": "피의 제단", "kind": "BloodAltar", "eligibleFloors": [1, 2, 3, 4, 5], "weight": 14, "choices": [
        {"option": 1, "conditions": [{"op": "NodeBuffCandidate", "poolId": _NODE_BUFF}, {"op": "CurrentHpAtLeast", "value": 8}],
         "costs": [{"op": "CurrentHpLoss", "value": 8}], "effects": [{"op": "GainNodeBuff", "poolId": _NODE_BUFF}]},
        {"option": 2, "conditions": [{"op": "NodeBuffCandidate", "poolId": _NODE_BUFF}, {"op": "RunDeckAtLeast", "value": 1}],
         "costs": [{"op": "RemoveRunCard", "count": 1}], "effects": [{"op": "GainNodeBuff", "poolId": _NODE_BUFF}]},
        _LEAVE]},
    "EVT_CURSED_CHEST": {"displayName": "저주 상자", "kind": "Standard", "eligibleFloors": [1, 2, 3, 4, 5], "weight": 14, "choices": [
        {"option": 1, "conditions": [{"op": "RelicCandidate", "poolId": _RELIC_NORMAL}], "costs": [], "effects": [
            {"op": "GainRelic", "poolId": _RELIC_NORMAL},
            {"op": "Branch", "outcomes": [{"weight": 40, "effects": [_curse("CUR_003")]}, {"weight": 60, "effects": []}]}]},
        {"option": 2, "conditions": [], "costs": [], "effects": [{"op": "GainGold", "value": 20}]},
        _LEAVE]},
    "EVT_SOUL_PRISON": {"displayName": "영혼 감옥", "kind": "SpecialCombat", "eligibleFloors": [1, 2, 3, 4, 5], "weight": 14, "choices": [
        {"option": 1, "conditions": [{"op": "ClassCardCandidates", "count": 3}, {"op": "EncounterAvailable", "encounterId": "ENC.F{floor}.N3"}],
         "costs": [], "effects": [{"op": "Branch", "outcomes": [
             {"weight": 50, "effects": [_CLASS_CHOICE3]},
             {"weight": 50, "effects": [{"op": "SpecialBattle", "encounterId": "ENC.F{floor}.N3", "victoryEffects": [
                 _CLASS_CHOICE3, {"op": "GainGold", "valueByFloor": [8, 12, 16, 20, 24]}, {"op": "HealRequest", "value": 3}]}]}]}]},
        {"option": 2, "conditions": [], "costs": [], "effects": [{"op": "HealRequest", "value": 12}]},
        _LEAVE]},
    "EVT_WANDER_MERCHANT": {"displayName": "방랑 상인", "kind": "Standard", "eligibleFloors": [1, 4, 5], "weight": 22, "choices": [
        {"option": 1, "conditions": [{"op": "GoldAtLeast", "value": 20}, {"op": "ClassCardCandidates", "count": 3}],
         "costs": [{"op": "GoldPay", "value": 20}], "effects": [_CLASS_CHOICE3]},
        {"option": 2, "conditions": [{"op": "CurrentHpAtLeast", "value": 4}, {"op": "ClassCardCandidates", "count": 1}],
         "costs": [{"op": "CurrentHpLoss", "value": 4}], "effects": [{"op": "RandomClassCard", "count": 1}]},
        _LEAVE]},
    "EVT_FORGOTTEN_SHRINE": {"displayName": "잊힌 제단", "kind": "Standard", "eligibleFloors": [1, 2], "weight": 22, "choices": [
        {"option": 1, "conditions": [], "costs": [], "effects": [{"op": "HealRequest", "value": 12}]},
        {"option": 2, "conditions": [{"op": "RunDeckAtLeast", "value": 1}], "costs": [{"op": "RemoveRunCard", "count": 1}],
         "effects": [{"op": "GainGold", "value": 15}]},
        _LEAVE]},
    "EVT_DARK_WAGER": {"displayName": "어둠의 내기", "kind": "Standard", "eligibleFloors": [2, 3, 5], "weight": 22, "choices": [
        {"option": 1, "conditions": [], "costs": [], "effects": [{"op": "Branch", "outcomes": [
            {"weight": 50, "effects": [{"op": "ChooseOne", "options": [[{"op": "HealRequest", "value": 16}], [{"op": "GainGold", "value": 20}]]}]},
            {"weight": 50, "effects": [{"op": "CurrentHpLoss", "value": 10}]}]}]},
        {"option": 2, "conditions": [{"op": "ClassCardCandidates", "count": 1}], "costs": [], "effects": [{"op": "Branch", "outcomes": [
            {"weight": 50, "effects": [{"op": "RandomClassCard", "count": 1}]}, {"weight": 50, "effects": [_curse("CUR_002")]}]}]},
        _LEAVE]},
    "EVT_GRAVE_WHISPER": {"displayName": "묘지의 속삭임", "kind": "Standard", "eligibleFloors": [3, 4], "weight": 22, "choices": [
        {"option": 1, "conditions": [{"op": "ClassCardCandidates", "count": 3}], "costs": [],
         "effects": [_curse("CUR_005"), _CLASS_CHOICE3]},
        {"option": 2, "conditions": [], "costs": [], "effects": [{"op": "HealRequest", "value": 10}]},
        _LEAVE]},
}


def official_slot_kind(floor: int, position: int):
    if position in (1, 2, 7):
        return "Battle"
    return {5: "Elite", 8: "Rest", 9: "Boss", 3: REST_OR_EVENT_KIND, 4: REST_OR_EVENT_KIND,
            6: REST_OR_EVENT_KIND if floor == 1 else "Shop"}.get(position)


def official_slot_encounter(floor: int, position: int):
    suffix = {1: "N1", 2: "N2", 7: "N3", 5: "E1", 9: "B1"}.get(position)
    return f"ENC.F{floor}.{suffix}" if suffix else None


OFFICIAL_SLOTS = {
    f"NODE.F{f}.P{p}": {"displayName": f"{f}층 {p}번 칸 템플릿", "kind": official_slot_kind(f, p), "floor": f, "position": p,
                         **({"encounterId": official_slot_encounter(f, p)} if official_slot_encounter(f, p) else {})}
    for f in range(1, 6) for p in range(1, 10)
}


def _rev_describe(v) -> str:
    if v is None:
        return "null"
    if isinstance(v, bool):
        return "true" if v else "false"
    return json.dumps(v, ensure_ascii=False, separators=(",", ":")) if isinstance(v, (list, dict)) else str(v)


def run_event_json_equals(a, b) -> bool:
    """C# RunEventDataSchema.JsonEquals와 같다. 객체 키 순서 무시, 배열 순서·불리언≠수 구분."""
    if a is None or b is None:
        return a is None and b is None
    if isinstance(a, bool) or isinstance(b, bool):
        return isinstance(a, bool) and isinstance(b, bool) and a == b
    ai, bi = _boss_try_strict_int(a), _boss_try_strict_int(b)
    if ai is not None and bi is not None:
        return ai == bi
    if isinstance(a, str):
        return isinstance(b, str) and a == b
    if isinstance(a, list):
        return isinstance(b, list) and len(a) == len(b) and all(run_event_json_equals(x, y) for x, y in zip(a, b))
    if isinstance(a, dict):
        return isinstance(b, dict) and len(a) == len(b) and all(k in b and run_event_json_equals(v, b[k]) for k, v in a.items())
    return False


def _rev_param_errors(path, ptype, v, floors, errs, refs):
    if ptype in ("PosInt", "NegInt"):
        n = _boss_try_strict_int(v)
        if n is None:
            errs.append((path, f"정수여야 합니다 (문자열·소수·불리언 금지, 실제: {_rev_describe(v)})."))
        elif (n < 1) if ptype == "PosInt" else (n > -1):
            errs.append((path, "양의 정수여야 합니다." if ptype == "PosInt" else "음의 정수여야 합니다."))
    elif ptype == "Bool":
        if not isinstance(v, bool):
            errs.append((path, f"JSON boolean이어야 합니다 (실제: {_rev_describe(v)})."))
    elif ptype in ("Pool", "Card", "Encounter"):
        if not isinstance(v, str) or not v.strip():
            errs.append((path, "참조 ID는 비어 있지 않은 문자열이어야 합니다."))
            return
        if ptype == "Encounter" and FLOOR_TOKEN in v:
            if v != "ENC.F" + FLOOR_TOKEN + ".N3":
                errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: 층 치환 참조는 ENC.F{{floor}}.N3만 허용합니다."))
                return
            for f in floors or []:
                refs.append((f"{path}[F{f}]", v.replace(FLOOR_TOKEN, str(f)), "Encounter"))
            return
        if "{" in v:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: 이 참조에는 치환 표기를 쓸 수 없습니다."))
            return
        refs.append((path, v, ptype))
    elif ptype == "FloorValues":
        if not isinstance(v, list) or len(v) != 5:
            errs.append((path, f"1~5층 값 5개의 정수 배열이어야 합니다 (실제: {_rev_describe(v)})."))
            return
        for k, x in enumerate(v):
            _rev_param_errors(f"{path}[{k}]", "PosInt", x, floors, errs, refs)
    elif ptype == "Effects":
        _rev_steps_errors(path, v, "E", floors, errs, refs, allow_empty=False)
    elif ptype == "Outcomes":
        if not isinstance(v, list) or len(v) < 2:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: Branch outcomes는 2개 이상의 객체 배열이어야 합니다."))
            return
        total, weights_ok = 0, True
        for k, o in enumerate(v):
            op = f"{path}[{k}]"
            if not isinstance(o, dict):
                errs.append((op, "분기는 객체여야 합니다."))
                weights_ok = False
                continue
            for key in o:
                if key not in ("weight", "effects"):
                    errs.append((f"{op}.{key}", f"{RUN_EVENT_STRUCT_TAG}: 분기 허용 키는 weight·effects입니다."))
            w = _boss_try_strict_int(o.get("weight"))
            if w is None or w < 1:
                errs.append((f"{op}.weight", "분기 weight는 양의 정수여야 합니다."))
                weights_ok = False
            else:
                total += w
            if "effects" not in o:
                errs.append((f"{op}.effects", f"{RUN_EVENT_STRUCT_TAG}: 분기에는 effects 배열이 필요합니다 (빈 배열 허용)."))
            else:
                _rev_steps_errors(f"{op}.effects", o["effects"], "E", floors, errs, refs, allow_empty=True)
        if weights_ok and total != 100:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: Branch 가중치 합은 100이어야 합니다 (실제 {total})."))
    elif ptype == "Options":
        if not isinstance(v, list) or len(v) < 2:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: ChooseOne options는 2개 이상의 효과 배열이어야 합니다."))
            return
        for k, opt in enumerate(v):
            _rev_steps_errors(f"{path}[{k}]", opt, "E", floors, errs, refs, allow_empty=False)


def _rev_steps_errors(path, raw, where, floors, errs, refs, allow_empty):
    if not isinstance(raw, list):
        errs.append((path, f"단계 목록은 배열이어야 합니다 (실제: {_rev_describe(raw)})."))
        return 0
    if not allow_empty and not raw:
        errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: 단계 목록은 비어 있을 수 없습니다."))
    for k, step in enumerate(raw):
        sp = f"{path}[{k}]"
        if not isinstance(step, dict):
            errs.append((sp, "단계는 객체여야 합니다."))
            continue
        op = step.get("op")
        if not isinstance(op, str) or op not in EVENT_OPS:
            errs.append((f"{sp}.op", f"{RUN_EVENT_STRUCT_TAG}: 승인되지 않은 op입니다 (실제: {_rev_describe(op)})."))
            continue
        allowed_where, keys = EVENT_OPS[op]
        if where not in allowed_where:
            errs.append((f"{sp}.op", f"{RUN_EVENT_STRUCT_TAG}: op '{op}'는 이 위치에 둘 수 없습니다."))
            continue
        for key in step:
            if key != "op" and key not in keys:
                errs.append((f"{sp}.{key}", f"{RUN_EVENT_STRUCT_TAG}: op '{op}'의 허용 키가 아닙니다."))
        for key, ptype in keys.items():
            if key not in step:
                if op != "GainGold":
                    errs.append((f"{sp}.{key}", f"{RUN_EVENT_STRUCT_TAG}: op '{op}'에는 '{key}'가 필요합니다."))
                continue
            _rev_param_errors(f"{sp}.{key}", ptype, step[key], floors, errs, refs)
        if op == "GainGold" and (("value" in step) == ("valueByFloor" in step)):
            errs.append((sp, f"{RUN_EVENT_STRUCT_TAG}: GainGold는 value 또는 valueByFloor 중 하나만 가집니다."))
    return len(raw)


def _rev_choices_errors(raw, floors, errs, refs):
    if not isinstance(raw, list):
        errs.append(("choices", f"필드 'choices'는 선택지 객체 배열이어야 합니다 (실제: {_rev_describe(raw)})."))
        return
    if len(raw) != 3:
        errs.append(("choices", f"{RUN_EVENT_STRUCT_TAG}: 선택지는 정확히 3개(①·②·③ 떠나기)여야 합니다 (실제 {len(raw)})."))
    for i, choice in enumerate(raw):
        path = f"choices[{i}]"
        if not isinstance(choice, dict):
            errs.append((path, "선택지는 객체여야 합니다."))
            continue
        for key in choice:
            if key not in ("option", "conditions", "costs", "effects"):
                errs.append((f"{path}.{key}", f"{RUN_EVENT_STRUCT_TAG}: 선택지 허용 키는 option·conditions·costs·effects입니다."))
        if _boss_try_strict_int(choice.get("option")) != i + 1:
            errs.append((f"{path}.option", f"{RUN_EVENT_STRUCT_TAG}: option은 순서대로 {i + 1}이어야 합니다."))
        count = 0
        for part, where in (("conditions", "C"), ("costs", "K"), ("effects", "E")):
            if part not in choice:
                errs.append((f"{path}.{part}", f"{RUN_EVENT_STRUCT_TAG}: 선택지에는 '{part}' 배열이 필요합니다 (빈 배열 허용)."))
                continue
            count += _rev_steps_errors(f"{path}.{part}", choice[part], where, floors, errs, refs, allow_empty=True)
        if i == 2 and count != 0:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: ③은 비용·효과 없는 실제 떠나기여야 합니다 (RD-12 §7.2 공통)."))
        if i < 2 and isinstance(choice.get("costs"), list) and isinstance(choice.get("effects"), list) \
                and len(choice["costs"]) + len(choice["effects"]) == 0:
            errs.append((path, f"{RUN_EVENT_STRUCT_TAG}: ①·②는 비용 또는 효과가 있어야 합니다."))


def _rev_distinct_floors(row, errs):
    """C# DataSchemaValidator.TryReadDistinctIntArray(1..5)와 같은 판정."""
    raw = row.get("eligibleFloors")
    if raw is None:
        errs.append(("eligibleFloors", "배열 필드 'eligibleFloors'는 null 대신 생략하거나 정수 배열이어야 합니다."))
        return None
    if not isinstance(raw, list):
        errs.append(("eligibleFloors", f"필드 'eligibleFloors'는 정수 배열이어야 합니다 (실제: {_rev_describe(raw)})."))
        return None
    if not raw:
        errs.append(("eligibleFloors", "배열 필드 'eligibleFloors'는 비어 있을 수 없습니다."))
        return None
    out, ok = [], True
    for i, x in enumerate(raw):
        n = _boss_try_strict_int(x)
        if n is None:
            errs.append((f"eligibleFloors[{i}]", "배열 필드 'eligibleFloors'의 요소는 정수여야 합니다."))
            ok = False
        elif not 1 <= n <= 5:
            errs.append((f"eligibleFloors[{i}]", f"배열 필드 'eligibleFloors' 값 {n}이 허용 범위 [1, 5] 밖입니다."))
            ok = False
        elif n in out:
            errs.append((f"eligibleFloors[{i}]", f"배열 필드 'eligibleFloors'에 중복 값 {n}이 있습니다."))
            ok = False
        else:
            out.append(n)
    return out if ok else None


def event_row_errors(rid: str, row: dict, check_official: bool = True):
    """EventDef 한 행 → (refs [(field, target, kind)], errs [(field, message)]). C# RunEventDataSchema.ValidateEventRow와 같은 판정."""
    errs, refs = [], []
    spec = OFFICIAL_EVENTS.get(rid)
    if check_official and spec is None:  # 접두어와 무관하게 공식 8종 밖 ID는 모두 거부한다
        errs.append(("id", f"{RUN_EVENT_EXACT_TAG} 8종에 등록되지 않은 EventDef ID입니다 (융합 성소 등 MVP 제외, RD-18 §6.16)."))
    floors = None
    if "eligibleFloors" in row:
        floors = _rev_distinct_floors(row, errs)
    elif check_official:
        errs.append(("eligibleFloors", "공식 EventDef는 eligibleFloors가 필수입니다 (RD-18 §6.16)."))
    if "weight" in row:
        w = _boss_try_strict_int(row["weight"])
        if w is None:
            errs.append(("weight", f"필드 'weight'는 정수여야 합니다 (실제: {_rev_describe(row['weight'])})."))
        elif w < 1:
            errs.append(("weight", "필드 'weight'는 양의 정수여야 합니다 (RD-12 E01)."))
    elif check_official:
        errs.append(("weight", "공식 EventDef는 weight가 필수입니다 (RD-18 §6.16)."))
    if "choices" in row:
        _rev_choices_errors(row["choices"], floors, errs, refs)
    elif check_official:
        errs.append(("choices", "공식 EventDef는 choices가 필수입니다 (RD-18 §6.16)."))
    if row.get("kind") == "BloodAltar" or rid == "EVT_BLOOD_ALTAR":
        errs.extend(_rev_altar_consistency(row))
    if not check_official or spec is None:
        return refs, errs
    allowed = set(EVENT_FIELDS) | (set(BLOOD_ALTAR_EXTRA_FIELDS) if spec["kind"] == "BloodAltar" else set())
    for col in row:
        if col not in allowed:
            errs.append((col, f"{RUN_EVENT_EXACT_TAG} EventDef 승인 열 밖 필드입니다 (RD-18 §6.16)."))
    if spec["kind"] == "BloodAltar":
        for f in BLOOD_ALTAR_EXTRA_FIELDS:
            if f not in row:
                errs.append((f, f"{RUN_EVENT_EXACT_TAG} 피의 제단은 '{f}'가 필수입니다 (RD-18 §8·§6.16)."))
        if "nodeBuffPoolId" in row and row["nodeBuffPoolId"] != _NODE_BUFF:
            errs.append(("nodeBuffPoolId", f"{RUN_EVENT_EXACT_TAG} 피의 제단 nodeBuffPoolId는 {_NODE_BUFF}여야 합니다."))
    if row.get("displayName") != spec["displayName"]:
        errs.append(("displayName", f"{RUN_EVENT_EXACT_TAG} 표시명은 '{spec['displayName']}'여야 합니다."))
    if row.get("kind") != spec["kind"]:
        errs.append(("kind", f"{RUN_EVENT_EXACT_TAG} 종류는 '{spec['kind']}'여야 합니다."))
    if floors is not None and floors != spec["eligibleFloors"]:
        errs.append(("eligibleFloors", f"{RUN_EVENT_EXACT_TAG} 적격 층은 {spec['eligibleFloors']}이어야 합니다 (RD-12 §7.2)."))
    w = _boss_try_strict_int(row.get("weight"))
    if w is not None and w != spec["weight"]:
        errs.append(("weight", f"{RUN_EVENT_EXACT_TAG} 원시 가중치는 {spec['weight']}여야 합니다 (RD-18 §6.16 D-03)."))
    if row.get("choices") is not None and not run_event_json_equals(row["choices"], spec["choices"]):
        errs.append(("choices", f"{RUN_EVENT_EXACT_TAG} 선택지 조건·비용·효과·순서·확률·참조가 RD-12 §7.2·RD-21 §18 정본과 다릅니다 (RD-18 §6.16 FIX-05)."))
    return refs, errs


def _rev_altar_consistency(row) -> list:
    oc = _boss_try_strict_int(row.get("option1HpCost"))
    choices = row.get("choices")
    if oc is None or not isinstance(choices, list) or not choices:
        return []
    c1 = choices[0]
    if not isinstance(c1, dict) or not isinstance(c1.get("costs"), list):
        return []
    loss = None
    for s in c1["costs"]:
        if isinstance(s, dict) and s.get("op") == "CurrentHpLoss":
            lv = _boss_try_strict_int(s.get("value"))
            if lv is not None:
                loss = lv
    if loss != oc:
        return [("option1HpCost", f"{RUN_EVENT_STRUCT_TAG}: 피의 제단 option1HpCost는 ① CurrentHpLoss 비용({loss if loss is not None else '없음'})과 같아야 합니다.")]
    return []


def official_event_presence_errors(events: dict) -> list:
    """C# ValidateOfficialEventPresence와 같다. events: id → row. 반환 [(id, field, message)]."""
    errs = [(eid, "id", f"{RUN_EVENT_EXACT_TAG} 이벤트 '{eid}'가 없습니다 (EventDef 8종, RD-18 §6.16).") for eid in OFFICIAL_EVENTS if eid not in events]
    if errs:
        return errs
    for f in range(1, 6):
        count = total = 0
        for row in events.values():
            floors = row.get("eligibleFloors")
            if not isinstance(floors, list) or not any(_boss_try_strict_int(x) == f for x in floors):
                continue
            count += 1
            w = _boss_try_strict_int(row.get("weight"))
            total += w if w is not None else 0
        if count != 6 or total != 100:
            errs.append((f"F{f}", "weight", f"{RUN_EVENT_EXACT_TAG} {f}층 이벤트 후보는 6종, 원시 가중치 합 100이어야 합니다 (실제 {count}종/{total}, RD-12 §7.2, D-03)."))
    return errs


def map_slot_row_errors(rid: str, row: dict, check_official: bool = True) -> list:
    """MapSlotTemplate 한 행 → [(field, message)]. C# RunEventDataSchema.ValidateMapSlotRow와 같은 판정."""
    errs = []
    kind = row.get("kind")
    fl, ps = _boss_try_strict_int(row.get("floor")), _boss_try_strict_int(row.get("position"))
    floor_ok = fl is not None and 1 <= fl <= 5
    pos_ok = ps is not None and 1 <= ps <= 9
    if kind == REST_OR_EVENT_KIND and floor_ok and pos_ok and official_slot_kind(fl, ps) != REST_OR_EVENT_KIND:
        errs.append(("kind", f"{RUN_EVENT_STRUCT_TAG}: RestOrEvent는 1층 P3·P4·P6, 2~5층 P3·P4에만 둘 수 있습니다 (위치 F{fl}.P{ps}, D-01)."))
    if not check_official:
        return errs
    spec = OFFICIAL_SLOTS.get(rid)
    if spec is None:
        errs.append(("id", f"{RUN_EVENT_EXACT_TAG} 칸 템플릿 45칸(NODE.F1.P1~NODE.F5.P9)에 등록되지 않은 ID입니다."))
        return errs
    for col in row:
        if col not in SLOT_FIELDS:
            errs.append((col, f"{RUN_EVENT_EXACT_TAG} MapSlotTemplate 승인 열 밖 필드입니다 (RD-18 §6.16)."))
    if row.get("displayName") != spec["displayName"]:
        errs.append(("displayName", f"{RUN_EVENT_EXACT_TAG} 표시명은 '{spec['displayName']}'여야 합니다."))
    if not floor_ok or fl != spec["floor"]:
        errs.append(("floor", f"{RUN_EVENT_EXACT_TAG} floor는 {spec['floor']}이어야 합니다."))
    if not pos_ok or ps != spec["position"]:
        errs.append(("position", f"{RUN_EVENT_EXACT_TAG} position은 {spec['position']}이어야 합니다."))
    if kind != spec["kind"]:
        errs.append(("kind", f"{RUN_EVENT_EXACT_TAG} 칸 유형은 '{spec['kind']}'여야 합니다 (RD-11 §2.1, D-01)."))
    expected = spec.get("encounterId")
    if (row.get("encounterId") != expected) if expected else ("encounterId" in row):
        errs.append(("encounterId", f"{RUN_EVENT_EXACT_TAG} encounterId는 '{expected}'여야 합니다 (RD-18 §9)." if expected
                     else f"{RUN_EVENT_EXACT_TAG} 비전투 칸에는 encounterId를 둘 수 없습니다."))
    return errs



def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="MS-05 도메인별 staging .xlsx 정적 검증")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--input", type=pathlib.Path, action="append", help="검증할 staging .xlsx 파일")
    group.add_argument("--dir", type=pathlib.Path, help="staging .xlsx 디렉터리")
    args = parser.parse_args(argv)

    if args.dir is not None:
        if not args.dir.is_dir():
            print(f"staging 디렉터리가 없습니다: {args.dir}", file=sys.stderr)
            return 1
        paths = sorted(args.dir.glob("*.xlsx"))
    else:
        paths = list(args.input)

    report = validate_workbooks(paths)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    sys.exit(main())
