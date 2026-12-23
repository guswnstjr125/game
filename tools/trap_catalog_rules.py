"""함정 카드·효과 데이터 계약 (전체 재설계 상세 설계 §6.3 DC-TRP-01·04·15, §8.2 DR-01~DR-04, IMP-093).

C# `TrapDataSchema`와 같은 판정이다. 카드·효과 ID와 이름·클래스·참조는 고정하고, 비용·피해량·상태 수치는
PROVISIONAL이라 여기서 고정하지 않는다 (MS-08 측정 뒤 확정). 수치의 현재 값은 시험이 지킨다.
"""
from __future__ import annotations

TRAP_FAMILY = "F23"
TRAP_BRANCH_TARGET = "TrapTriggered"
TRAP_EVENTS = (
    "TrapEnemyAttack", "TrapEnemySpecial", "TrapEnemySpawned", "TrapAllyLethal",
    "TrapAllyDied", "TrapPlayerHpLost", "TrapEnemyStatusApplied",
)
# 공격받는 아군이 정해지는 조건만 TriggerTarget을 쓴다 (§6.3.6 통과 조건 4)
TRAP_TARGET_EVENTS = ("TrapEnemyAttack", "TrapAllyLethal")
TRAP_ONLY_SCOPES = ("TriggerActor", "TriggerTarget")
TRAP_KIND_SCOPES = {
    "Damage": ("TriggerActor", "AllEnemyMonsters"),
    "ApplyStatus": ("TriggerActor", "AllEnemyMonsters"),
    "Shield": ("TriggerTarget",),
    "Draw": ("Player",),
}
TRAP_KIND_SOURCE = {"Damage": "SkillDamageFormula", "Shield": "ShieldAbsorbAndExpire", "ApplyStatus": None, "Draw": None}
TRAP_EXPIRE_MIN, TRAP_EXPIRE_MAX = 1, 10
# 카드 ID -> (이름, classId, 효과 ID)
OFFICIAL_TRAP_CARDS = {
    "RD15_C_COM_TR01": ("가시 덫", "COM", "EFF.COM.TR01"),
    "RD15_C_COM_TR02": ("버팀목 장치", "COM", "EFF.COM.TR02"),
    "RD15_C_COM_TR03": ("경보 종", "COM", "EFF.COM.TR03"),
    "RD15_C_COM_TR04": ("연막 통", "COM", "EFF.COM.TR04"),
    "RD15_C_BEA_TR01": ("곰덫", "CLASS.BEA", "EFF.BEA.TR01"),
    "RD15_C_BEA_TR02": ("독침 함정", "CLASS.BEA", "EFF.BEA.TR02"),
    "RD15_C_BEA_TR03": ("몰이 그물", "CLASS.BEA", "EFF.BEA.TR03"),
    "RD15_C_BEA_TR04": ("피 냄새", "CLASS.BEA", "EFF.BEA.TR04"),
    "RD15_C_BEA_TR05": ("역습 신호", "CLASS.BEA", "EFF.BEA.TR05"),
    "RD15_C_BEA_TR06": ("추적 표식", "CLASS.BEA", "EFF.BEA.TR06"),
}
OFFICIAL_TRAP_EFFECTS = frozenset(spec[2] for spec in OFFICIAL_TRAP_CARDS.values())
_CARD_PREFIXES = ("RD15_C_COM_TR", "RD15_C_BEA_TR")
_EFFECT_PREFIXES = ("EFF.COM.TR", "EFF.BEA.TR")


def is_trap_card_id(card_id) -> bool:
    return isinstance(card_id, str) and card_id.startswith(_CARD_PREFIXES)


def is_trap_effect_id(effect_id) -> bool:
    return isinstance(effect_id, str) and effect_id.startswith(_EFFECT_PREFIXES)


def is_trap_effect(row: dict) -> bool:
    event = row.get("triggerEvent")
    return isinstance(event, str) and event.startswith("Trap")


def _amount_ok(value) -> bool:
    return type(value) is int and 1 <= value <= 2147483647


def trap_effect_errors(effect_id: str, row: dict):
    """DR-03: 함정 효과 한 행. 일반 효과가 함정 전용 대상을 빌려 쓰는 것도 막는다."""
    official = is_trap_effect_id(effect_id)
    if official and effect_id not in OFFICIAL_TRAP_EFFECTS:
        yield "id", "공식 함정 효과 10종에 등록되지 않은 ID입니다 (DR-03)."
    if not is_trap_effect(row):
        if official:
            yield "triggerEvent", f"함정 효과의 triggerEvent는 {'/'.join(TRAP_EVENTS)} 중 하나여야 합니다 (DR-03)."
        if row.get("targetScope") in TRAP_ONLY_SCOPES:
            yield "targetScope", f"'{row['targetScope']}'는 함정 효과 전용 대상입니다 (DR-03)."
        return
    event = row["triggerEvent"]
    if event not in TRAP_EVENTS:
        yield "triggerEvent", f"승인되지 않은 함정 발동 조건 '{event}'입니다 (DR-03)."
        return
    kind, scope = row.get("kind"), row.get("targetScope")
    if kind == "Composite":
        if event == "TrapEnemyStatusApplied":
            yield "kind", "TrapEnemyStatusApplied의 statusId는 조건 상태이므로 Composite를 쓸 수 없습니다 (DR-03)."
        if scope != "TriggerActor":
            yield "targetScope", "함정 복합 효과의 대상은 TriggerActor여야 합니다 (DR-03)."
        yield from _composite_errors(row)
        return
    if kind not in TRAP_KIND_SCOPES:
        yield "kind", f"함정 효과 kind는 Damage/ApplyStatus/Shield/Draw/Composite만 허용됩니다 (실제 '{kind}', DR-03)."
        return
    if scope == "TriggerTarget" and event not in TRAP_TARGET_EVENTS:
        yield "targetScope", f"TriggerTarget은 공격 대상이 있는 조건에서만 쓸 수 있습니다 (실제 {event}, DR-03)."
    elif scope not in TRAP_KIND_SCOPES[kind]:
        yield "targetScope", f"{kind} 함정의 대상은 {'/'.join(TRAP_KIND_SCOPES[kind])}여야 합니다 (DR-03)."
    if not _amount_ok(row.get("amount")):
        yield "amount", "1 이상의 32비트 정수가 필요합니다 (DR-03)."
    if row.get("applicationMode") != "Grant":
        yield "applicationMode", "함정 효과는 Grant여야 합니다 (DR-03)."
    source = TRAP_KIND_SOURCE[kind]
    if row.get("sourceFilter") != source or ("sourceFilter" in row) != (source is not None):
        rule = f"'{source}'여야" if source else "비워 두어야"
        yield "sourceFilter", f"{kind} 함정의 sourceFilter는 {rule} 합니다 (DR-03)."
    if event == "TrapEnemyStatusApplied":
        if kind == "ApplyStatus":
            yield "kind", "TrapEnemyStatusApplied의 statusId는 조건 상태이므로 ApplyStatus를 쓸 수 없습니다 (DR-03)."
        if not isinstance(row.get("statusId"), str) or not row["statusId"].strip():
            yield "statusId", "TrapEnemyStatusApplied는 조건 상태 statusId가 필수입니다 (DR-03)."
    elif kind == "ApplyStatus":
        if not isinstance(row.get("statusId"), str) or not row["statusId"].strip():
            yield "statusId", "ApplyStatus 함정은 statusId가 필수입니다 (DR-03)."
    elif "statusId" in row:
        yield "statusId", "상태를 쓰지 않는 함정에는 statusId를 둘 수 없습니다 (DR-03)."
    allowed = {"id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope", "sourceFilter", "statusId"}
    for extra in sorted(row.keys() - allowed):
        yield extra, "함정 효과에 승인되지 않은 필드입니다 (DR-03)."


def _composite_errors(row: dict):
    branches = row.get("branches")
    if not isinstance(branches, list) or len(branches) != 1 or not isinstance(branches[0], dict):
        yield "branches", "함정 복합 효과는 분기 1개여야 합니다 (DR-03)."
        return
    branch = branches[0]
    if branch.keys() != {"target", "when", "steps"} or branch["target"] != TRAP_BRANCH_TARGET or branch["when"] != {}:
        yield "branches[0]", f"분기는 target {TRAP_BRANCH_TARGET}, when {{}}, steps만 가집니다 (DR-03)."
        return
    steps = branch["steps"]
    if not isinstance(steps, list) or len(steps) != 2 or not all(isinstance(s, dict) for s in steps):
        yield "branches[0].steps", "함정 복합 효과는 단계가 정확히 2개여야 합니다 (DR-03)."
        return
    shapes = (("Damage", {"op", "to", "amount", "mode"}), ("ApplyStatus", {"op", "to", "statusId", "amount", "after"}))
    for i, (step, (op, fields)) in enumerate(zip(steps, shapes)):
        path = f"branches[0].steps[{i}]"
        if step.get("op") != op or step.keys() != fields:
            yield path, f"{i + 1}단계는 {op}({', '.join(sorted(fields))})여야 합니다 (DR-03)."
            continue
        if step["to"] != "TriggerActor":
            yield path + ".to", "단계 대상은 TriggerActor여야 합니다 (DR-03)."
        if not _amount_ok(step["amount"]):
            yield path + ".amount", "1 이상의 32비트 정수가 필요합니다 (DR-03)."
        if op == "Damage" and step["mode"] != "SkillDamageFormula":
            yield path + ".mode", "SkillDamageFormula가 필요합니다 (DR-03)."
        if op == "ApplyStatus":
            if step["after"] != "Survived":
                yield path + ".after", "2단계 조건은 Survived여야 합니다 (DR-03)."
            if not isinstance(step["statusId"], str) or not step["statusId"].strip():
                yield path + ".statusId", "참조 ID가 필요합니다."


def trap_card_errors(card_id: str, row: dict):
    """DR-01·DR-02: `delayed`·`trapExpireRounds` 키워드와 공식 함정 카드 10장의 고정 항목."""
    delayed = row.get("delayed") is True
    if "delayed" in row and type(row["delayed"]) is not bool:
        yield "delayed", "delayed는 bool이어야 합니다 (DR-01)."
    if "trapExpireRounds" in row:
        rounds = row["trapExpireRounds"]
        if not delayed:
            yield "trapExpireRounds", "trapExpireRounds는 delayed: true 카드에만 쓸 수 있습니다 (DR-02)."
        if type(rounds) is not int or not TRAP_EXPIRE_MIN <= rounds <= TRAP_EXPIRE_MAX:
            yield "trapExpireRounds", f"trapExpireRounds는 {TRAP_EXPIRE_MIN}~{TRAP_EXPIRE_MAX} 정수여야 합니다 (DR-02)."
    if delayed:
        if row.get("kind") != "Skill":
            yield "delayed", "delayed는 Skill 카드 전용입니다 (DR-01)."
        for field in ("echo", "ethereal", "sacrificeMin", "sacrificeMax", "effectIds"):
            if field in row and row[field] is not False:
                yield field, f"delayed 카드는 {field}와 함께 쓸 수 없습니다 (DR-01)."
        if not isinstance(row.get("effectId"), str):
            yield "effectId", "delayed 카드는 effectId 하나가 필수입니다 (DR-01)."
        if not is_trap_card_id(card_id):
            yield "id", "공식 함정 카드 10종에 등록되지 않은 ID입니다 (DR-04)."
    if not is_trap_card_id(card_id):
        return
    spec = OFFICIAL_TRAP_CARDS.get(card_id)
    if spec is None:
        yield "id", "공식 함정 카드 10종에 등록되지 않은 ID입니다 (DR-04)."
        return
    if not delayed:
        yield "delayed", "공식 함정 카드는 delayed: true가 필수입니다 (DR-01)."
    for field, expected in zip(("displayName", "classId", "effectId"), spec):
        if row.get(field) != expected:
            yield field, f"공식 함정 카드 '{card_id}'의 {field}는 '{expected}'여야 합니다 (DR-04)."


def validate_trap_references(table_rows: dict, reference_tables, errors: list[str]) -> None:
    """함정 효과는 delayed 카드의 effectId만 가리키고, 가리키는 카드가 하나 이상 있어야 한다 (§6.3.6 통과 조건 1·2)."""
    effects = table_rows.get("EffectDef", {})
    traps = {eid for eid, (_, row) in effects.items() if is_trap_effect(row)}
    used = set()
    for table in reference_tables:
        for rec_id, (dom, row) in table_rows.get(table, {}).items():
            refs = [("effectId", row["effectId"])] if isinstance(row.get("effectId"), str) else []
            if isinstance(row.get("effectIds"), list):
                refs += [(f"effectIds[{i}]", e) for i, e in enumerate(row["effectIds"]) if isinstance(e, str)]
            delayed = table == "CardDef" and row.get("delayed") is True
            for field, eid in refs:
                if eid in traps:
                    if delayed and field == "effectId":
                        used.add(eid)
                    else:
                        errors.append(f"{dom}/{table}/{rec_id}.{field}: 함정 효과 '{eid}'는 delayed 카드의 effectId만 가리킬 수 있습니다 (DR-01).")
                elif delayed and eid in effects:
                    errors.append(f"{dom}/{table}/{rec_id}.{field}: delayed 카드의 효과 '{eid}'는 함정 발동 조건을 가져야 합니다 (DR-01).")
    for eid in sorted(traps - used):
        errors.append(f"{effects[eid][0]}/EffectDef/{eid}.id: 가리키는 delayed 카드가 없는 함정 효과입니다 (DR-03).")
