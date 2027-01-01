#!/usr/bin/env python3
"""공식 문구 표의 필수 키 산출·변환·검사 (IMP-092 #388, RD-18 §17, DC-DAT-03).

- 필수 키는 공식 카탈로그와 이 파일의 승인 계약 목록에서만 계산한다. 문구 표를 읽어 키를 만들지 않는다.
- 문구 표는 표시 전용이다. 공식 테이블 16종과 콘텐츠 지문(DLCF1)에 들어가지 않는다.
- 변환 명령: python3 tools/export_game_data.py --text [--check]
- 완전성 검사: python3 tools/check_design.py 의 o3_official_text

인자 표현 (열 args, JSON 문자열 배열). 한 항목이 치환 인자 하나를 정의한다.
  이름=행ID/필드경로          공식 카탈로그 값. 배열 원소는 `순번:확인자`로 적는다.
                               확인자(op·stepKind·분기 조건 등)가 데이터와 다르면 실패하므로 순서가 바뀐 데이터를 잘못 읽지 않는다.
  이름=행ID/필드경로>필드경로 앞 값이 가리키는 행의 필드 (목록이면 원소마다)
  이름=text:문구키            같은 표의 다른 문구 (키워드 이름)
  이름=@의미                  화면이 실행 중에 넘기는 값. 뒤에 뜻을 적는다.
값이 공식 ID이면 이름으로 바꾸고, 목록이면 가운뎃점으로 잇는다.
"""
import json
import pathlib
import re
import struct

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
CATALOG = ROOT / "DarkLegion" / "OfficialCatalog"
WORKBOOK = ROOT / "DarkLegion" / "OfficialText.xlsx"
OUTPUT = ROOT / "DarkLegion" / "OfficialText"
FILE_NAME = "official_text_ko.json"
FONT = ROOT / "DarkLegion" / "Assets" / "_Project" / "Fonts" / "NotoSansKR" / "NotoSansKR-Regular.otf"
SHEET = "Text_ko"
COLUMNS = ("key", "ko", "args", "numeral_ok", "note")
MAX_LENGTH = 400

KEY = re.compile(r"[a-z]+(\.[A-Za-z0-9_-]+)+")
PLACEHOLDER = re.compile(r"\{([^{}]*)\}")
ARG_NAME = re.compile(r"[a-z][a-z0-9_]*")
BUILT_IN_EFFECTS = {"Sacrifice", "CrusadePressure", "CreateBattleCurse"}

# ---- 승인 계약에서 온 키 (카탈로그에 행이 없는 것) ----
# 뒤에 만드는 화면의 새 문구는 그 화면의 Issue가 이 목록과 문구 표에 함께 더한다 (RD-18 §17).

KEYWORDS = ("Exhaust", "Ethereal", "Echo", "Trap", "TauntDefensive", "TauntOffensive",
            "Sacrifice", "Fusion", "Evolution", "Revive")
TRAP_CONDITIONS = ("TrapEnemyAttack", "TrapEnemySpecial", "TrapEnemySpawned", "TrapAllyLethal",
                   "TrapAllyDied", "TrapPlayerHpLost", "TrapEnemyStatusApplied")
LOCKED_CLASSES = ("CLASS.ELE", "CLASS.BEA", "CLASS.HOL")
ACTIVE_ACHIEVEMENTS = ("ACH_CLEAR_F1", "ACH_CLEAR_F5")
GUIDES = tuple(f"T{n:02}" for n in range(1, 15)) + (
    "C-NEC-1", "C-ELE-1", "C-ELE-2", "C-BEA-1", "C-HOL-1", "C-HOL-2")

CONTRACT_KEYS = (
    ("키워드", "DC-DAT-03, RD-07 §9~§11, RD-06 §5, RD-08, RD-09", "#388",
     [f"keyword.{k}.{part}" for k in KEYWORDS for part in ("name", "desc")]),
    ("함정 발동 조건", "RD07-Y10, 상세 설계 §6.3.1", "#388 (카드 설명 10장은 #389)",
     [f"trap.when.{k}" for k in TRAP_CONDITIONS]),
    ("층", "RP-06 F88, DC-DAT-03", "#388", [f"floor.{n}.{part}" for n in range(1, 6) for part in ("name", "intro")]),
    ("세계관", "DC-DAT-03, docs/design/29 §3 배경·엔딩 구조", "#388", ["world.background", "world.ending"]),
    ("클래스 해금", "RD-13 해금 순서·C03 (NEU는 해금·기록 표시에 한정)", "#388 (화면 #236)",
     [f"class.{c}.unlock" for c in LOCKED_CLASSES]
     + ["class.CLASS.NEU.name", "class.CLASS.NEU.unlock", "class.CLASS.NEU.achieved", "class.CLASS.NEU.unavailable"]),
    ("도전과제", "RD-13 활성 도전과제 2종", "#388 (화면 #236)",
     [f"ach.{a}.{part}" for a in ACTIVE_ACHIEVEMENTS for part in ("name", "cond")]),
    ("안내", "상세 설계 §6.4.1 안내 20개, OVL-04", "#388 (화면은 안내 구현 Issue)",
     [f"guide.{g}.{part}" for g in GUIDES for part in ("title", "body")]),
    ("화면", "RD-20 §4·§5·§9·§11·§12, 상세 설계 §6.1.1·DC-TRP-03·OVL-04", "#388 (이후 화면의 새 문구는 각 화면 Issue)", [
        "ui.monster.no_trait",
        "ui.title.no_run", "ui.title.run_in_progress", "ui.title.legacy_save",
        "ui.class.difficulty_normal", "ui.class.start_relic",
        "ui.save.saving", "ui.save.settling",
        "ui.battle.resumed", "ui.battle.restart_notice",
        "ui.battle.reserve", "ui.battle.reserve_empty", "ui.battle.reserve_hint", "ui.battle.acts_next_round",
        "ui.lock.processing", "ui.lock.enemy_turn", "ui.lock.await_choice", "ui.lock.saving",
        "ui.auto.busy", "ui.auto.no_attacker", "ui.auto.no_target", "ui.auto.await_choice",
        "ui.card.trap_full", "ui.card.top_used_revivable", "ui.card.top_used_non_revivable", "ui.card.top_already_used",
        "ui.event.hp_zero_warning",
        "ui.result.victory", "ui.result.defeat_hp", "ui.result.defeat_deck", "ui.result.abandoned",
        "ui.guide.ask", "ui.guide.show", "ui.guide.skip", "ui.guide.next", "ui.guide.close", "ui.guide.disable_all"]),
    ("오류", "RD-20 §11.3", "#388 (화면 #236)", [
        "err.save_corrupt", "err.save_unsupported", "err.save_unknown_definition", "err.save_previous_version",
        "err.save_content_changed", "err.settlement_mismatch", "err.battle_stopped"]),
    ("전투 기록", "PNL-02 표시 정보, RD-20 §14", "#388 (화면과 추가 사건은 #249)", [
        "log.round", "log.attack", "log.damage", "log.heal", "log.status", "log.death",
        "log.reinforce", "log.trap", "log.auto_attack"]),
    ("전투 기록 추가", "PNL-02 필수 테스트(사건 종류 전부의 문장), RD-20 §14", "#249", [
        "log.player", "log.summon", "log.summon_failed", "log.enemy_summon",
        "log.enemy_summon_partial", "log.enemy_summon_no_slot", "log.enemy_summon_limit",
        "log.token", "log.intent", "log.enemy_action", "log.enemy_action_on",
        "log.enemy_blocked", "log.enemy_no_target", "log.retarget", "log.phase",
        "log.card", "log.crystal", "log.draw", "log.recycle",
        "log.overflow", "log.card_created", "log.card_removed", "log.echo_reserved",
        "log.echo", "log.sacrifice", "log.sacrifice_skipped", "log.revive",
        "log.revive_failed", "log.mark_added", "log.mark_removed", "log.fusion",
        "log.fusion_skipped", "log.fusion_material", "log.fusion_result", "log.evolution_progress",
        "log.evolved", "log.evolution_activated", "log.element_changed", "log.element_enhanced",
        "log.attack_bonus", "log.defense_bonus", "log.node_buff", "log.floor_debuff",
        "log.boss_debuff", "log.boss_debuff_ended", "log.trap_installed", "log.trap_removed",
        "log.stopped", "log.action.DirectAttack", "log.action.SingleSpecial", "log.action.MonsterArea",
        "log.action.FullArea", "log.action.PlayerOnly", "log.action.StatusApply", "log.action.Buff",
        "log.action.Summon", "log.action.OtherSpecial", "log.action.Disabled"]),
    ("시작 유물·예약·할인 표시", "RD-20 §6.1·§10.5, PNL-02, 01 D-120", "#424", [
        "ui.battle.crystal_reserved", "ui.card.discount",
        "ui.relic.starter", "ui.relic.normal", "ui.relic.boss", "ui.relic.starter_tag", "ui.relic.starter_locked",
        "log.relic.RD17-S01", "log.relic.RD17-S02", "log.relic.RD17-S03", "log.relic.RD17-S04"]),
    ("예고 조건·능력치 내역·상태 기간·특성 한도·층 이동", "RD-20 §6.2·§9.1·§10·§13", "#395", [
        "ui.intent.retarget", "ui.intent.blocked", "ui.intent.execute_risk", "ui.intent.traps",
        "ui.intent.can_change", "ui.stat.breakdown", "ui.stat.base", "ui.stat.combat", "ui.stat.timed",
        "ui.stat.source", "ui.stat.position", "ui.stat.relic", "ui.status.rounds", "ui.status.standing",
        "ui.status.decays", "ui.status.stays", "ui.status.more", "ui.limit.header", "ui.limit.line",
        "ui.limit.line_to", "ui.limit.scope.Round", "ui.limit.scope.Entity", "ui.limit.scope.OriginalCard",
        "ui.limit.when.OnSummon", "ui.limit.when.OnSummonOrSelfRevived", "ui.limit.when.OnSelfRevived",
        "ui.limit.when.AfterDirectAttack", "ui.limit.when.AfterDirectAttackReceived", "ui.limit.when.OnKill",
        "ui.limit.when.PlayerTurnStart", "ui.limit.when.OtherAllyDied", "ui.limit.when.OtherTokenDied",
        "ui.limit.when.OtherAllySacrificed", "ui.limit.when.OtherAllyEvolved",
        "ui.limit.when.OtherAllyRevived", "ui.limit.when.OtherAllyActualHealed",
        "ui.limit.when.FusionResultPlaced", "ui.limit.effect.Damage", "ui.limit.effect.CreateToken",
        "ui.limit.effect.AllyAtkAdd", "ui.limit.effect.ExtraAttack", "ui.limit.effect.Heal",
        "ui.limit.effect.EvolutionOrRevivalBundle", "ui.limit.target.DirectAttackTarget",
        "ui.limit.target.DirectAttacker", "ui.limit.target.AllEnemyMonsters",
        "ui.limit.target.EarliestLivingEnemy", "ui.limit.target.EarliestOtherLivingAlly",
        "ui.limit.target.MostDamagedOtherHealableAllyTieByOrder", "ui.limit.target.OtherLivingAllyMonsters",
        "ui.limit.target.EvolvedAlly", "ui.limit.target.RevivedAlly", "ui.limit.target.PlacedFusionResult",
        "ui.zone.node_buffs", "ui.zone.floor_debuffs", "ui.zone.none", "ui.floor.moved", "ui.floor.hp"]),
)


# ---- 카탈로그 ----

class Catalog:
    """공식 카탈로그 JSON 16종의 읽기 전용 보기."""

    def __init__(self, tables):
        self.tables = tables
        self.rows = {row["id"]: row for rows in tables.values() for row in rows}

    @classmethod
    def load(cls, folder=CATALOG):
        return cls({p.stem: json.loads(p.read_text(encoding="utf-8"))["rows"]
                    for p in sorted(pathlib.Path(folder).glob("*.json"))})

    def of(self, table):
        return self.tables.get(table, [])

    def effects_of(self, row):
        ids = row.get("effectIds") or ([row["effectId"]] if row.get("effectId") else [])
        return [i for i in ids if i not in BUILT_IN_EFFECTS]

    def evolution_of(self, monster_id):
        return next((r["id"] for r in self.of("EvolutionPathDef") if r["fromMonsterId"] == monster_id), None)

    def monster_has_trait(self, monster):
        """데이터에 효과·도발·진화가 있거나, 소환 카드에 소환 효과가 있으면 특성이 있다."""
        return bool(self.effects_of(monster) or monster.get("taunt") or self.evolution_of(monster["id"])
                    or any(c.get("monsterId") == monster["id"] and self.effects_of(c) for c in self.of("CardDef")))


def outcomes_of(effects):
    """선택지 효과의 확률 분기. 분기가 없으면 결과는 하나다."""
    return next((e["outcomes"] for e in effects if e["op"] == "Branch"), None)


def required_keys(catalog):
    """{키: (분류, 근거, 책임)}. 문구 표를 받지 않는다."""
    out = {}

    def add(group, basis, owner, keys):
        for key in keys:
            if key in out:
                raise ValueError(f"필수 키가 두 근거에서 나왔습니다: {key}")
            out[key] = (group, basis, owner)

    def ids(table):
        return [r["id"] for r in catalog.of(table)]

    own = "#388"
    add("카드", "CardDef", own + " (함정 카드 추가분은 #389)", [f"card.{i}.desc" for i in ids("CardDef")])
    add("아군 몬스터", "AllyMonsterDef 가운데 특성이 있는 것", own,
        [f"monster.{r['id']}.desc" for r in catalog.of("AllyMonsterDef") if catalog.monster_has_trait(r)])
    add("적", "EnemyDef", own, [f"enemy.{i}.desc" for i in ids("EnemyDef")])
    add("보스 단계", "BossPatternDef.steps", own,
        [f"boss.{r['id']}.step.{s['step']}" for r in catalog.of("BossPatternDef") for s in r["steps"]])
    add("유물", "RelicDef", own, [f"relic.{i}.desc" for i in ids("RelicDef")])
    add("노드 버프", "NodeBuffDef", own, [f"nodebuff.{i}.desc" for i in ids("NodeBuffDef")])
    add("층 디버프", "FloorEffectDef", own, [f"floordebuff.{i}.desc" for i in ids("FloorEffectDef")])
    add("상태", "StatusDef (이름은 displayName이 한국어가 아닌 것만)", own,
        [f"status.{i}.desc" for i in ids("StatusDef")]
        + [f"status.{r['id']}.name" for r in catalog.of("StatusDef") if not re.search("[가-힣]", r["displayName"])])
    add("클래스", "ClassDef, DC-CLS-04 대표 전략", own,
        [f"class.{i}.{part}" for i in ids("ClassDef") for part in ("identity", "strategy1", "strategy2")])
    for event in catalog.of("EventDef"):
        base = f"event.{event['id']}"
        keys = [base + ".body"]
        for choice in event["choices"]:
            option = f"{base}.opt{choice['option']}"
            branches = outcomes_of(choice["effects"])
            keys.append(option + ".label")
            keys += [f"{option}.result.{b}" for b in
                     (["done"] if branches is None else [f"branch{i + 1}" for i in range(len(branches))])]
        keys += [f"{base}.disabled.{op}" for op in
                 dict.fromkeys(c["op"] for choice in event["choices"] for c in choice["conditions"])]
        add("이벤트", "EventDef.choices (제목은 displayName)", own, keys)
    for group, basis, owner, keys in CONTRACT_KEYS:
        add(group, basis, owner, keys)
    return out


# ---- 치환 인자 ----

def tag_of(item):
    """배열 원소가 무엇인지 확인하는 표시. 없으면 None."""
    if not isinstance(item, dict):
        return None
    for field in ("op", "stepKind", "monsterId"):
        if field in item:
            return item[field]
    if "option" in item:
        return f"opt{item['option']}"
    when = item.get("when")
    return "+".join(str(when[k]) for k in sorted(when)) if when else None


def split_reference(source):
    """'행ID/경로>경로' → (행ID, [경로, ...])"""
    row_id, slash, path = source.partition("/")
    if not slash or not row_id or not path:
        raise ValueError(f"'{source}'는 '행ID/필드경로' 형식이 아닙니다")
    return row_id, path.split(">")


def walk(value, path):
    for segment in path.split("."):
        if isinstance(value, list):
            number, colon, tag = segment.partition(":")
            if not number.isdigit() or int(number) >= len(value):
                raise ValueError(f"배열에 '{segment}'번째 값이 없습니다")
            value = value[int(number)]
            want = tag_of(value)
            if (tag or None) != want:
                raise ValueError(f"'{segment}'의 확인자가 데이터({want})와 다릅니다")
        elif isinstance(value, dict):
            if segment not in value:
                raise ValueError(f"필드 '{segment}'가 없습니다")
            value = value[segment]
        else:
            raise ValueError(f"'{segment}'를 읽을 수 없는 값입니다")
    return value


def resolve(catalog, source):
    """참조가 가리키는 원본 값."""
    row_id, paths = split_reference(source)
    if row_id not in catalog.rows:
        raise ValueError(f"공식 ID '{row_id}'가 없습니다")
    value = walk(catalog.rows[row_id], paths[0])
    for path in paths[1:]:
        def follow(target):
            if target not in catalog.rows:
                raise ValueError(f"'{target}'는 공식 ID가 아닙니다")
            return walk(catalog.rows[target], path)
        value = [follow(v) for v in value] if isinstance(value, list) else follow(value)
    return value


def display(catalog, value, names):
    if isinstance(value, list) and value:
        return "·".join(display(catalog, v, names) for v in value)
    if isinstance(value, bool) or value is None:
        raise ValueError("화면에 보일 수 없는 값입니다")
    if isinstance(value, (int, float)):
        return str(value)
    if isinstance(value, str) and value in catalog.rows:
        return names.get(f"status.{value}.name") or catalog.rows[value]["displayName"]
    raise ValueError(f"'{value}'는 수치나 공식 ID가 아닙니다")


def parse_args(row):
    out = {}
    for item in row.get("args", []):
        name, equal, source = item.partition("=") if isinstance(item, str) else ("", "", "")
        if not equal or not ARG_NAME.fullmatch(name) or not source or source == "@":
            raise ValueError(f"인자 '{item}'는 '이름=출처' 형식이 아닙니다")
        if name in out:
            raise ValueError(f"인자 '{name}'가 두 번 정의되었습니다")
        out[name] = source
    return out


def render(catalog, row, texts):
    """완성 문장. 실행 중 인자는 {이름}으로 남긴다."""
    values = {}
    for name, source in parse_args(row).items():
        if source.startswith("@"):
            values[name] = "{" + name + "}"
        elif source.startswith("text:"):
            values[name] = texts[source[5:]]
        else:
            values[name] = display(catalog, resolve(catalog, source), texts)
    return PLACEHOLDER.sub(lambda m: values[m.group(1)], row["ko"])


# ---- 문장이 빠뜨리면 안 되는 데이터 ----

# 화면 문장으로 쓰지 않는 필드: 정렬·연결·단계 번호
STRUCTURE_FIELDS = {"id", "displayName", "step", "option", "floor", "requiredPhase", "minTargets", "sacrificeMin"}
# 데이터 값 → 문장에 있어야 하는 말
WORDING = {
    ("limitScope", "Round"): "라운드당", ("limitScope", "Combat"): "전투당", ("limitScope", "Visit"): "방문당",
    ("duration", "RoundEnd"): "이번 라운드", ("duration", "NextRoundEnd"): "다음 라운드",
    ("duration", "EntityOrBattleEnd"): "전투", ("after", "Survived"): "생존", ("after", "Killed"): "처치",
    ("after", "Healed"): "실제 회복", ("limit", "OncePerEntity"): "개체당", ("limit", "OncePerStage"): "단계당",
    ("limit", "ActiveSameDefinition"): "중첩", ("limit", "OncePerRoundRegistrationAndTrigger"): "라운드당",
    ("targetScope", "AllEnemyMonsters"): "모든 적 몬스터", ("targetScope", "AllLivingAllyMonsters"): "모든 아군",
    ("triggerEvent", "OnSummon"): "소환 시", ("triggerEvent", "OnDeath"): "사망 시",
    ("triggerEvent", "PlayerTurnStart"): "턴 시작", ("triggerEvent", "OnKill"): "처치",
    ("triggerEvent", "OnDraw"): "드로우", ("triggerEvent", "OnSelfRevived"): "부활",
    ("triggerEvent", "OtherAllyRevived"): "부활", ("triggerEvent", "OtherAllyEvolved"): "진화",
    ("triggerEvent", "FusionResultPlaced"): "융합", ("triggerEvent", "SacrificeSucceeded"): "희생",
    ("mode", "FixedShieldable"): "고정 피해", ("sourceFilter", "FixedShieldable"): "고정 피해",
    ("skippable", True): "건너뛸",
}


class Needs:
    """문장이 반드시 담아야 하는 참조와 말."""

    def __init__(self, catalog):
        self.catalog = catalog
        self.references = set()
        self.words = set()
        self.texts = set()

    def collect(self, row_id, value, path=""):
        """수치와 공식 ID를 가리키는 값을 모두 모은다."""
        if isinstance(value, dict):
            for field, child in value.items():
                if (field, child if isinstance(child, (str, bool)) else None) in WORDING:
                    self.words.add(WORDING[field, child])
                if field in STRUCTURE_FIELDS:
                    continue
                self.collect(row_id, child, f"{path}.{field}" if path else field)
        elif isinstance(value, list):
            if value and not any(isinstance(v, (dict, list)) for v in value):
                if any(not isinstance(v, str) or v in self.catalog.rows for v in value):
                    self.references.add(f"{row_id}/{path}")
                return
            for i, child in enumerate(value):
                tag = tag_of(child)
                self.collect(row_id, child, f"{path}.{i}" + (f":{tag}" if tag else ""))
        elif isinstance(value, bool):
            return
        elif isinstance(value, (int, float)) or isinstance(value, str) and value in self.catalog.rows:
            self.references.add(f"{row_id}/{path}")

    def effect(self, effect_id):
        row = self.catalog.rows[effect_id]
        self.collect(effect_id, row)
        if row["kind"] == "ShopRefreshFree":  # 0은 "무료"라는 뜻이다
            self.references.discard(f"{effect_id}/amount")

    def fields(self, row, *names):
        self.collect(row["id"], {n: row[n] for n in names if n in row})

    def monster(self, monster):
        for effect_id in self.catalog.effects_of(monster):
            self.effect(effect_id)
        if monster.get("taunt"):
            self.texts.add("keyword.TauntDefensive.name")
        path = self.catalog.evolution_of(monster["id"])
        if path:
            row = self.catalog.rows[path]
            self.texts.add("keyword.Evolution.name")
            self.fields(row, "requiredRounds", "toMonsterId", "outcomes")


def needs_of(catalog, key):
    """콘텐츠 키의 문장이 빠뜨리면 안 되는 것. 데이터가 없는 키는 None."""
    need = Needs(catalog)
    group, _, rest = key.partition(".")
    if group == "card":
        card = catalog.rows[rest.removesuffix(".desc")]
        for effect_id in catalog.effects_of(card):
            need.effect(effect_id)
        if card.get("monsterId"):
            need.monster(catalog.rows[card["monsterId"]])
        need.fields(card, "sacrificeMax")
        if card.get("delayed"):  # 함정: 효과 행의 발동 조건 문구를 그대로 보여야 한다 (DR-01, RD07-Y10)
            need.texts.add("keyword.Trap.name")
            need.texts.add("trap.when." + catalog.rows[card["effectId"]]["triggerEvent"])
        for flag, keyword in (("exhaust", "Exhaust"), ("ethereal", "Ethereal")):
            if card.get(flag):
                need.texts.add(f"keyword.{keyword}.name")
    elif group == "monster":
        monster = catalog.rows[rest.removesuffix(".desc")]
        need.monster(monster)
        for card in catalog.of("CardDef"):
            if card.get("monsterId") == monster["id"]:
                need.fields(card, "sacrificeMax")
                for effect_id in catalog.effects_of(card):
                    need.effect(effect_id)
    elif group == "enemy":
        enemy = catalog.rows[rest.removesuffix(".desc")]
        need.monster(enemy)
        need.fields(enemy, "attackCount", "summonEnemyId", "summonCount", "summonCombatLimit", "curseCardId",
                    "curseCount", "curseActionStep", "combatSpawnLimit", "fieldConcurrentLimit")
        for pattern in catalog.of("BossPatternDef"):
            if pattern["bossId"] == enemy["id"]:
                need.fields(pattern, "phaseTransitionHpThreshold")
                if "phase2EffectId" in pattern:
                    need.effect(pattern["phase2EffectId"])
    elif group == "boss":
        pattern_id, _, number = rest.rpartition(".step.")
        pattern = catalog.rows[pattern_id]
        index = int(number) - 1
        step = pattern["steps"][index]
        if "effectId" in step:
            need.effect(step["effectId"])
        need.collect(pattern_id, {k: v for k, v in step.items() if k != "effectId"}, f"steps.{index}:{step['stepKind']}")
    elif group == "relic":
        relic = catalog.rows[rest.removesuffix(".desc")]
        need.effect(relic["effectId"])
        need.fields(relic, "limitCount", "limitScope")
    elif group == "nodebuff":
        need.fields(catalog.rows[rest.removesuffix(".desc")], "value")
    elif group == "status" and rest.endswith(".desc"):
        need.fields(catalog.rows[rest.removesuffix(".desc")], "maxStacks")
    elif group == "event":
        m = re.fullmatch(r"(\w+)\.opt(\d)\.label", rest)
        if m:
            index = int(m.group(2)) - 1
            choice = catalog.rows[m.group(1)]["choices"][index]
            for part in ("costs", "effects"):
                need.collect(m.group(1), choice[part], f"choices.{index}:opt{m.group(2)}.{part}")
            need.references = {r for r in need.references if not r.endswith(("poolId", "encounterId"))}
        m = re.fullmatch(r"(\w+)\.disabled\.(\w+)", rest)
        if m:
            for i, choice in enumerate(catalog.rows[m.group(1)]["choices"]):
                for j, condition in enumerate(choice["conditions"]):
                    if condition["op"] == m.group(2) and "value" in condition:
                        need.references.add(f"{m.group(1)}/choices.{i}:opt{choice['option']}.conditions.{j}:{condition['op']}.value")
    else:
        return None
    return need


# ---- 검사 ----

def validate_shape(rows):
    """표 하나만으로 알 수 있는 오류 [(키, 이유)]. 변환과 완전성 검사가 함께 쓴다."""
    errors = []
    seen = set()
    for row in rows:
        key, ko = row.get("key"), row.get("ko")

        def bad(reason):
            errors.append((key if isinstance(key, str) else "?", reason))

        extra = set(row) - set(COLUMNS)
        if extra:
            bad(f"모르는 필드: {', '.join(sorted(extra))}")
        if not isinstance(key, str) or not KEY.fullmatch(key):
            bad("키 형식이 틀렸습니다")
            continue
        if key in seen:
            bad("중복 키입니다")
        seen.add(key)
        if not isinstance(ko, str) or not ko.strip():
            bad("문구가 비었거나 문자열이 아닙니다")
            continue
        if len(ko) > MAX_LENGTH:
            bad(f"{len(ko)}자입니다. {MAX_LENGTH}자까지 쓸 수 있습니다")
        if ko != ko.strip() or "\r" in ko or "\t" in ko:
            bad("앞뒤 공백, 탭, CR을 쓸 수 없습니다")
        if "args" in row and not isinstance(row["args"], list):
            bad("args는 문자열 배열이어야 합니다")
            continue
        if not isinstance(row.get("numeral_ok", False), bool):
            bad("numeral_ok는 true/false여야 합니다")
        if "note" in row and not isinstance(row["note"], str):
            bad("note는 문자열이어야 합니다")
        try:
            args = parse_args(row)
        except ValueError as error:
            bad(str(error))
            continue
        used = PLACEHOLDER.findall(ko)
        plain = PLACEHOLDER.sub("", ko)
        if "{" in plain or "}" in plain:
            bad("중괄호가 맞지 않습니다")
        for name in dict.fromkeys(used):
            if name not in args:
                bad(f"등록되지 않은 인자 '{name}'를 씁니다")
        for name in args:
            if name not in used:
                bad(f"인자 '{name}'를 쓰지 않습니다")
        digits = re.search(r"\d", plain)
        if digits and not row.get("numeral_ok"):
            bad("문장에 수치를 직접 적었습니다. 데이터 인자를 쓰거나 numeral_ok와 사유를 적으세요")
        if row.get("numeral_ok") and not (row.get("note") or "").strip():
            bad("numeral_ok에는 note에 사유가 필요합니다")
        if row.get("numeral_ok") and not digits:
            bad("수치가 없는 문장에 numeral_ok가 켜져 있습니다")
    return errors


def validate(rows, catalog, glyphs=None):
    """공식 근거와 대조한 전체 오류 [(키, 이유)]."""
    errors = validate_shape(rows)
    required = required_keys(catalog)
    table = {r["key"]: r for r in rows if isinstance(r.get("key"), str) and isinstance(r.get("ko"), str)}
    texts = {key: row["ko"] for key, row in table.items()}
    errors += [(key, f"필수 키가 없습니다 ({required[key][0]}: {required[key][1]})") for key in required if key not in table]
    errors += [(key, "허용되지 않은 키입니다. 공식 카탈로그와 승인 계약 목록에 없습니다") for key in table if key not in required]
    broken = {key for key, _ in errors}
    for key, row in table.items():
        if key in broken:
            continue
        ok = True
        for name, source in parse_args(row).items():
            try:
                if source.startswith("text:"):
                    target = source[5:]
                    if target not in texts:
                        raise ValueError(f"문구 '{target}'가 없습니다")
                    if "{" in texts[target]:
                        raise ValueError(f"문구 '{target}'에 다시 인자가 있습니다")
                elif not source.startswith("@"):
                    display(catalog, resolve(catalog, source), texts)
            except ValueError as error:
                ok = False
                errors.append((key, f"인자 '{name}': {error}"))
        if not ok:
            continue
        need = needs_of(catalog, key)
        if need:
            sources = set(parse_args(row).values())
            for reference in sorted(need.references):
                if not any(s == reference or s.startswith(reference + ">") for s in sources):
                    errors.append((key, f"데이터 값 {reference}가 문장에 없습니다"))
            for target in sorted(need.texts):
                if "text:" + target not in sources:
                    errors.append((key, f"키워드 {target}가 문장에 없습니다"))
            for word in sorted(need.words):
                if word not in row["ko"]:
                    errors.append((key, f"데이터의 조건을 나타내는 말 '{word}'가 문장에 없습니다"))
    top_card_ids = {
        cid
        for pool in catalog.of("PoolDef")
        if pool["id"].startswith("POOL.TOP.")
        for cid in pool.get("entries", [])
    }
    for card in catalog.of("CardDef"):
        if not card.get("monsterId"):
            continue
        mine = table.get(f"card.{card['id']}.desc")
        other = table.get(f"monster.{card['monsterId']}.desc") or table.get("ui.monster.no_trait")
        if not (mine and other):
            continue
        if card["id"] in top_card_ids:
            expected_ko = other["ko"] + " 전투당 손패에서 1회 직접 사용."
            if (mine["ko"], mine.get("args")) != (expected_ko, other.get("args")):
                errors.append((mine["key"], "TOP 카드 설명은 몬스터 특성 뒤에 '전투당 손패에서 1회 직접 사용.'을 붙여야 합니다"))
        elif (mine["ko"], mine.get("args")) != (other["ko"], other.get("args")):
            errors.append((mine["key"], "같은 몬스터의 특성 문장과 다릅니다"))
    if glyphs is not None:
        for key, ko in texts.items():
            lost = sorted({c for c in ko if c != "\n" and ord(c) not in glyphs})
            if lost:
                errors.append((key, f"제품 폰트에 없는 글자: {' '.join(lost)}"))
    return errors


def font_glyphs(path=FONT):
    """OpenType cmap(형식 4·12)에 있는 문자 코드."""
    data = pathlib.Path(path).read_bytes()
    count = struct.unpack(">H", data[4:6])[0]
    cmap = next(struct.unpack(">I", data[12 + 16 * i + 8:12 + 16 * i + 12])[0]
                for i in range(count) if data[12 + 16 * i:12 + 16 * i + 4] == b"cmap")
    found = set()
    for i in range(struct.unpack(">H", data[cmap + 2:cmap + 4])[0]):
        start = cmap + struct.unpack(">I", data[cmap + 8 + 8 * i:cmap + 12 + 8 * i])[0]
        form = struct.unpack(">H", data[start:start + 2])[0]
        if form == 12:
            for g in range(struct.unpack(">I", data[start + 12:start + 16])[0]):
                first, last, _ = struct.unpack(">III", data[start + 16 + 12 * g:start + 28 + 12 * g])
                found.update(range(first, last + 1))
        elif form == 4:
            size = struct.unpack(">H", data[start + 6:start + 8])[0]
            ends = struct.unpack(f">{size // 2}H", data[start + 14:start + 14 + size])
            starts = struct.unpack(f">{size // 2}H", data[start + 16 + size:start + 16 + 2 * size])
            for first, last in zip(starts, ends):
                if first != 0xFFFF:
                    found.update(range(first, last + 1))
    if not found:
        raise ValueError(f"{path}: 읽을 수 있는 cmap이 없습니다")
    return found


# ---- Excel → JSON ----

def read_workbook(path=WORKBOOK):
    """시트 Text_ko의 행. 빈 선택 열은 생략한다. 수식·오류 셀은 거부한다."""
    path = pathlib.Path(path)
    if not path.is_file():
        raise ValueError(f"입력 Excel 파일 누락: {path}")
    book = openpyxl.load_workbook(path, data_only=False, read_only=True)
    try:
        if SHEET not in book.sheetnames:
            raise ValueError(f"{path.name}: 시트 {SHEET}가 없습니다")
        lines = book[SHEET].iter_rows()
        header = [c.value for c in next(lines, ())]
        while header and header[-1] is None:
            header.pop()
        if tuple(header) != COLUMNS:
            raise ValueError(f"{path.name}/{SHEET}:1 열은 {', '.join(COLUMNS)} 순서여야 합니다")
        rows = []
        for number, cells in enumerate(lines, 2):
            where = f"{path.name}/{SHEET}:{number}"
            if any(c.data_type in {"e", "f"} for c in cells):
                raise ValueError(f"{where} 수식 또는 오류 셀은 값으로 확정해야 합니다")
            values = [c.value for c in cells]
            if all(v is None or v == "" for v in values):
                continue
            if any(v is not None for v in values[len(COLUMNS):]):
                raise ValueError(f"{where} 필드 이름 없는 열에 값이 있습니다")
            row = {k: v for k, v in zip(COLUMNS, values) if v is not None and v != ""}
            if "args" in row:
                try:
                    row["args"] = json.loads(row["args"])
                except (TypeError, ValueError) as error:
                    raise ValueError(f"{where} args: JSON 배열을 읽을 수 없습니다") from error
            if row.get("numeral_ok") is False:
                del row["numeral_ok"]
            rows.append(row)
        return rows
    finally:
        book.close()


def to_json(rows, source=f"OfficialText.xlsx/{SHEET}"):
    ordered = sorted(rows, key=lambda r: r["key"])
    return (json.dumps({"source": source, "rows": ordered}, ensure_ascii=False, sort_keys=True, indent=2,
                       allow_nan=False) + "\n").encode("utf-8")


def convert(workbook=WORKBOOK):
    """Excel을 읽어 표 자체의 오류를 거부하고 JSON 바이트를 만든다."""
    rows = read_workbook(workbook)
    errors = validate_shape(rows)
    if errors:
        raise ValueError("\n".join(f"{SHEET} {key}: {reason}" for key, reason in errors))
    return to_json(rows, f"{pathlib.Path(workbook).name}/{SHEET}")


def read_json(path=OUTPUT / FILE_NAME):
    """중복 JSON 키를 거부하고 문구 행을 읽는다."""
    def unique(pairs):
        out = {}
        for key, value in pairs:
            if key in out:
                raise ValueError(f"중복 JSON 키: {key}")
            out[key] = value
        return out
    document = json.loads(pathlib.Path(path).read_text(encoding="utf-8"), object_pairs_hook=unique)
    if not isinstance(document, dict) or set(document) != {"source", "rows"} or not isinstance(document["rows"], list) \
            or any(not isinstance(r, dict) for r in document["rows"]):
        raise ValueError("문구 JSON은 source와 rows(객체 배열)를 가져야 합니다")
    return document["rows"]


if __name__ == "__main__":
    import collections
    found = required_keys(Catalog.load())
    for name, number in collections.Counter(v[0] for v in found.values()).items():
        print(f"{name}\t{number}")
    print(f"합계\t{len(found)}")
