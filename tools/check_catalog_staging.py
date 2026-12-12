#!/usr/bin/env python3
"""MS-05 도메인별 staging Excel(.xlsx) 정적 검증기 (RD-18 §16, IMP-043A A-01~A-06).

사용법:
  python3 tools/check_catalog_staging.py --input DarkLegion/CatalogStaging/relics.xlsx
  python3 tools/check_catalog_staging.py --dir DarkLegion/CatalogStaging

주의:
- 본 검증기는 도메인 staging 단위 검증 전용이며, 16종 전체 공식 카탈로그 검증
  (export_game_data.py --catalog / DarkLegion.CatalogCheck / OfficialCatalogGate / check_design.py r17)을
  대체하거나 완화하지 않는다.
- 수식·오류 셀, 소유권 충돌, 중복 ID, 동일 도메인 누락 참조, 미등록 외부 참조는 즉시 실패한다.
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

APPROVED_EFFECT_KINDS = {
    "Damage", "DirectAttackModify", "Shield", "Heal", "CrystalRefund", "CrystalGain",
    "Draw", "Discard", "Exhaust", "ApplyStatus", "RemoveStatus", "CreateToken", "AllyAtkAdd",
    "ShopRefreshFree", "IncomingFlatReduction",
}
APPROVED_APP_MODES = {"Grant", "ModifyDelta"}
APPROVED_LIMIT_SCOPES = {"None", "Round", "Combat", "Visit", "OriginalCard"}
APPROVED_HANDLERS = {
    "Sacrifice", "Fusion", "Evolution", "Revive", "Execute", "BossPhase", "CreateBattleCurse", "CrusadePressure",
}
LEGACY_PREFIXES = ("REL_", "NEC_MON_", "ELE_MON_", "BEA_MON_", "HOL_MON_")
FORBIDDEN_IDS = {"STATUS_TAUNT", "RD15_C_G20", "RD15_C_G21", "RD15_C_G24"}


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
        if section.startswith("## 1."):
            registry[first_id] = "Card"
            if len(cols) >= 6:
                for tok in code_re.findall(cols[5]):
                    if tok.startswith("EFF."):
                        registry[tok] = "Effect"
        elif section.startswith("## 2."):
            registry[first_id] = "Token" if "토큰" in line else "AllyMonster"
        elif section.startswith("## 3."):
            registry[first_id] = "Enemy"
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
    if table == "EffectDef":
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
    if expected_kind in ("Status", "FloorEffect", "NodeBuff"):
        return "statuses-buffs.xlsx"
    if expected_kind == "Relic":
        return "relics.xlsx"
    if expected_kind == "Card":
        if target_id.startswith(("CUR_", "RD15_C_G")):
            return "cards-common.xlsx"
        if target_id.startswith("RD15_C_NEC_"):
            return "cards-nec.xlsx"
        if target_id.startswith("RD15_C_ELE_"):
            return "cards-ele.xlsx"
        if target_id.startswith("RD15_C_BEA_"):
            return "cards-bea.xlsx"
        if target_id.startswith("RD15_C_HOL_"):
            return "cards-hol.xlsx"
        return "cards-common.xlsx"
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
        "FusionRecipeDef": "FusionRecipe",
        "EvolutionPathDef": "EvolutionPath",
        "PoolDef": "Pool",
        "EventDef": "Event",
        "MapSlotTemplate": "MapSlotTemplate",
        "NodeBuffDef": "NodeBuff",
    }
    return mapping.get(table)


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

    def validate_eligible_floors(src_domain: str, rec_id: str, raw_val, min_f: int, max_f: int) -> None:
        if not isinstance(raw_val, list) or len(raw_val) == 0:
            errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors: 비어 있지 않은 정수 배열이어야 합니다.")
            return
        seen: set[int] = set()
        for i, item in enumerate(raw_val):
            if isinstance(item, bool) or not isinstance(item, int):
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 정수여야 합니다 ({item!r}).")
                continue
            if item < min_f or item > max_f:
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 허용 범위 [{min_f}, {max_f}] 밖 ({item}).")
                continue
            if item in seen:
                errors.append(f"{src_domain}/RelicDef/{rec_id}.eligibleFloors[{i}]: 중복 층 값 ({item}).")
                continue
            seen.add(item)

    # EffectDef 검증
    effects = table_rows.get("EffectDef", {})
    for rec_id, (dom, row) in effects.items():
        kind = row.get("kind")
        if kind not in APPROVED_EFFECT_KINDS:
            errors.append(f"{dom}/EffectDef/{rec_id}.kind: 승인되지 않은 kind '{kind}'.")
        app_mode = row.get("applicationMode", "Grant")
        if app_mode not in APPROVED_APP_MODES:
            errors.append(f"{dom}/EffectDef/{rec_id}.applicationMode: 허용되지 않은 값 '{app_mode}'.")
        if "amount" in row and (isinstance(row["amount"], bool) or not isinstance(row["amount"], int) or row["amount"] < 0):
            errors.append(f"{dom}/EffectDef/{rec_id}.amount: 0 이상 정수여야 합니다.")
        if "minFinalDamage" in row and (isinstance(row["minFinalDamage"], bool) or not isinstance(row["minFinalDamage"], int) or row["minFinalDamage"] < 1):
            errors.append(f"{dom}/EffectDef/{rec_id}.minFinalDamage: 1 이상 정수여야 합니다.")
        if kind == "IncomingFlatReduction" and "minFinalDamage" not in row:
            errors.append(f"{dom}/EffectDef/{rec_id}.minFinalDamage: IncomingFlatReduction은 minFinalDamage >= 1 필수.")
        if rec_id == "EFF.RELIC.N05" and (kind != "Shield" or app_mode != "ModifyDelta"):
            errors.append(f"{dom}/EffectDef/{rec_id}: 철 파편은 Shield + ModifyDelta여야 합니다.")
        if rec_id == "EFF.RELIC.N06" and (kind != "ApplyStatus" or app_mode != "ModifyDelta"):
            errors.append(f"{dom}/EffectDef/{rec_id}: 독안개 병은 ApplyStatus + ModifyDelta여야 합니다.")
        if "statusId" in row:
            if not isinstance(row["statusId"], str) or not row["statusId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.statusId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "statusId", row["statusId"], "Status")
        if "curseCardId" in row:
            if not isinstance(row["curseCardId"], str) or not row["curseCardId"].strip():
                errors.append(f"{dom}/EffectDef/{rec_id}.curseCardId: 비어 있지 않은 문자열이어야 합니다.")
            else:
                check_ref(dom, "EffectDef", rec_id, "curseCardId", row["curseCardId"], "Card")
                if row["curseCardId"] != "CUR_001":
                    errors.append(f"{dom}/EffectDef/{rec_id}.curseCardId: 전투 생성 저주는 CUR_001만 허용됩니다.")

    # RelicDef 검증
    for rec_id, (dom, row) in table_rows.get("RelicDef", {}).items():
        kind = row.get("kind")
        if kind not in ("Normal", "Boss"):
            errors.append(f"{dom}/RelicDef/{rec_id}.kind: Normal 또는 Boss여야 합니다.")
        pool_id = row.get("poolId")
        if not isinstance(pool_id, str) or not pool_id.strip():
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

        if "limitScope" in row or "limitCount" in row:
            scope = row.get("limitScope")
            if scope not in APPROVED_LIMIT_SCOPES:
                errors.append(f"{dom}/RelicDef/{rec_id}.limitScope: 허용되지 않은 값 '{scope}'.")
            elif scope != "None":
                cnt = row.get("limitCount")
                if isinstance(cnt, bool) or not isinstance(cnt, int) or cnt < 1:
                    errors.append(f"{dom}/RelicDef/{rec_id}.limitCount: 1 이상 정수 필수.")
                if not isinstance(row.get("successRule"), str) or not row["successRule"].strip():
                    errors.append(f"{dom}/RelicDef/{rec_id}.successRule: 한도 있는 유물은 successRule 필수.")
            elif "limitCount" in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.limitCount: limitScope=None이면 limitCount 금지.")

        if kind == "Boss":
            if "eligibleFloors" not in row:
                errors.append(f"{dom}/RelicDef/{rec_id}.eligibleFloors: 보스 유물은 eligibleFloors(1~4층) 필수.")
            else:
                validate_eligible_floors(dom, rec_id, row["eligibleFloors"], 1, 4)
        elif "eligibleFloors" in row:
            validate_eligible_floors(dom, rec_id, row["eligibleFloors"], 1, 5)

        if isinstance(eff_id, str) and eff_id in effects:
            if effects[eff_id][1].get("kind") == "ShopRefreshFree" and row.get("limitScope") != "Visit":
                errors.append(f"{dom}/RelicDef/{rec_id}.limitScope: ShopRefreshFree 유물은 Visit 한도 필수.")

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

    return {
        "ok": len(errors) == 0,
        "is_full_official_catalog": False,
        "note": "도메인 staging 검증 결과입니다. 16종 전체 OfficialCatalog 검증(IMP-044)을 대체하지 않습니다.",
        "errors": errors,
        "pending_external_references": pending_externals,
        "resolved_internal_references": resolved_internal,
    }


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
