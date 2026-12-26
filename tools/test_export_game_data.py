"""IMP-037A CLI 검증. 픽스처는 임시 디렉터리에서만 만든다."""
import json
import os
import pathlib
import subprocess
import sys
import shutil
import tempfile
import unittest
from unittest import mock

import openpyxl

sys.path.insert(0, str(pathlib.Path(__file__).parent))
import export_game_data  # noqa: E402

EXPORTER = pathlib.Path(__file__).with_name("export_game_data.py")
REPO = EXPORTER.parent.parent
TABLES = (
    "ClassDef", "CardDef", "AllyMonsterDef", "EnemyDef", "BossPatternDef",
    "EncounterDef", "StatusDef", "FloorEffectDef", "RelicDef", "EffectDef",
    "FusionRecipeDef", "EvolutionPathDef", "PoolDef", "EventDef",
    "MapSlotTemplate", "NodeBuffDef",
)
ENV = dict(os.environ, PYTHONIOENCODING="utf-8")


def write_fixture(path, change=lambda book: None):
    book = openpyxl.Workbook()
    book.remove(book.active)
    data = {name: [] for name in TABLES}

    def add(table, identifier, kind, **fields):
        data[table].append(dict(id=identifier, displayName=f"시험 {identifier}", kind=kind, **fields))

    for class_id, start_relic in (
        ("CLASS.NEC", "RD17-S01"),
        ("CLASS.ELE", "RD17-S02"),
        ("CLASS.BEA", "RD17-S03"),
        ("CLASS.HOL", "RD17-S04"),
    ):
        add("ClassDef", class_id, "Playable", startDeckSize=10, baseCrystal=3, handLimit=10, startRelicId=start_relic)
    for identifier, kind, count in [
        ("BURN", "Burn", 20), ("POISON", "Poison", 20), ("SHIELD", "Shield", 99),
        ("WEAK", "Weak", None), ("VULN", "Vulnerable", None), ("BIND", "Bind", None),
        ("STUN", "Stun", None), ("CANNOT_HEAL", "CannotHeal", None),
    ]:
        add("StatusDef", f"ST.{identifier}", kind, maxStacks=count)
    for code, kind, count in [("N", "Normal", 83), ("TOK", "Token", 3),
                              ("FUS", "Fusion", 7), ("EVO", "Evolution", 7)]:
        for i in range(1, count + 1):
            add("AllyMonsterDef", f"RD15_M_{code}{i:02}", kind, classId="CLASS.NEC", hp=6, atk=2, def_=0)

    add("EffectDef", "EFF.DMG", "Damage")
    add("EffectDef", "EFF.SHIELD", "Shield")
    add("EffectDef", "EFF.CRYSTAL", "CrystalGain")
    add("EffectDef", "EFF.ALLY_ATK", "AllyAtkAdd")
    add("EffectDef", "EFF.APPLY_VULN", "ApplyStatus", statusId="ST.VULN")
    # RD-18 §6.17·§7 (FIX-QA-05 #379): 공식 노드 버프 3종은 전용 공식 효과(EFF.NB.*)와 공식 수치로 연결한다.
    for name, kind, amount in [("ALLY_ATK", "AllyAtkAdd", 1), ("FIRST_CRYSTAL", "CrystalGain", 1), ("PLAYER_SHIELD", "Shield", 4)]:
        add("EffectDef", f"EFF.NB.{name}", kind, amount=amount)
    add("FloorEffectDef", "FD.CRUSADE_PRESSURE", "FloorDebuff", floor=5, effectId="EFF.APPLY_VULN")
    for code, kind, count in [("N", "Normal", 15), ("E", "Elite", 5), ("B", "Boss", 5)]:
        for i in range(1, count + 1):
            add("EnemyDef", f"RD16-{code}{i:02}", kind, hp=12, atk=4, def_=0)

    for floor in range(1, 6):
        boss_fields = {"curseCardId": "CUR_001"} if floor == 5 else {}
        add("BossPatternDef", f"BP.F{floor}", "Cycle", bossId=f"RD16-B{floor:02}",
            phaseTransitionCount=1, effectId="EFF.DMG", actionClass="SingleSpecial", **boss_fields)
        for pos, enc, kind, enemy in [
            (1, "N1", "Battle", f"N{(floor-1)*3+1:02}"), (2, "N2", "Battle", f"N{(floor-1)*3+2:02}"),
            (7, "N3", "Battle", f"N{(floor-1)*3+3:02}"), (5, "E1", "Elite", f"E{floor:02}"),
            (9, "B1", "Boss", f"B{floor:02}"), (3, None, "Event", None),
            (4, None, "Event", None), (6, None, "Shop", None), (8, None, "Rest", None),
        ]:
            enc_id = f"ENC.F{floor}.{enc}" if enc else None
            if enc:
                add("EncounterDef", enc_id, "Normal" if kind == "Battle" else kind,
                    floor=floor, enemyIds=[f"RD16-{enemy}"], queueEnemyIds=[])
            add("MapSlotTemplate", f"NODE.F{floor}.P{pos}", kind, floor=floor, position=pos, encounterId=enc_id)

    buff_ids = []
    for name in ("ALLY_ATK", "FIRST_CRYSTAL", "PLAYER_SHIELD"):
        buff_ids.append(f"NB.{name}")
        add("NodeBuffDef", f"NB.{name}", "NodeBuff", poolId="POOL.NODE_BUFF",
            effectId=f"EFF.NB.{name}", value=4 if name == "PLAYER_SHIELD" else 1)
    add("PoolDef", "POOL.NODE_BUFF", "NodeBuff", entries=buff_ids)
    for i in range(1, 5):
        add("RelicDef", f"RD17-S{i:02}", "Starter", effectId="EFF.SHIELD",
            limitScope="Combat", limitCount=1, successRule="ActualGainAtLeastOne")
    for code, kind, count in [("N", "Normal", 8), ("B", "Boss", 4)]:
        pool = f"POOL.RELIC.{kind.upper()}"
        refs = [f"RD17-{code}{i:02}" for i in range(1, count+1)]
        for identifier in refs:
            limits = dict(limitScope="Combat", limitCount=1, successRule="ActualGainAtLeastOne") if kind == "Normal" else {}
            add("RelicDef", identifier, kind, poolId=pool, effectId="EFF.SHIELD", **limits)
        add("PoolDef", pool, "Relic", entries=refs)
    for i in range(1, 91):
        add("CardDef", f"RD15_C_M{i:03}", "Monster", classId="CLASS.NEC", cost=1,
            monsterId=f"RD15_M_N{(i-1)%83+1:02}")
    for i in range(1, 98):
        add("CardDef", f"RD15_C_S{i:03}", "Skill", classId="COM" if i > 75 else "CLASS.NEC",
            cost=1, effectId="EFF.DMG")
    for i in range(1, 6):
        add("CardDef", f"CUR_{i:03}", "Curse", classId="CUR", cost=1)
    for i in range(1, 8):
        add("FusionRecipeDef", f"FUS_{i:02}", "Recipe", materialAId="RD15_M_N01",
            materialBId="RD15_M_N02", resultMonsterId=f"RD15_M_FUS{i:02}")
    add("EvolutionPathDef", "EVO_01", "Evolution", fromMonsterId="RD15_M_N01", toMonsterId="RD15_M_EVO01", weight=90)
    add("EventDef", "EVT_BLOOD_ALTAR", "BloodAltar", nodeBuffPoolId="POOL.NODE_BUFF", option1HpCost=8)

    for name, rows in data.items():
        sheet = book.create_sheet(name)
        columns = list(dict.fromkeys(key for row in rows for key in row))
        sheet.append(["def" if key == "def_" else key for key in columns])
        for row in rows:
            values = [row.get(key) for key in columns]
            sheet.append([json.dumps(value) if isinstance(value, list) else value for value in values])
    change(book)
    book.save(path)
    book.close()


OFFICIAL_CURSE_IDS = ("CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005")
OFFICIAL_CURSE_STATUSES = (("STATUS_BURN", "Burn"), ("STATUS_WEAK", "Weak"))


def _sheet_rows(sheet):
    header = [cell.value for cell in sheet[1]]
    return header, [list(row) for row in sheet.iter_rows(min_row=2, values_only=True)]


def apply_official_curse_fixture(book):
    """PM-FIX-02 RESUME-01: 공식 검증 경로(Official 문맥) 테스트 전용. 승인된 cards-common.xlsx의
    공식 저주 CardDef 5행과 EffectDef 5행(EFF.CUR_001~005)을 그대로 적용한다.
    같은 ID의 레거시 저주 행은 제자리에서 교체하고(카드 192·저주 5 유지), 새 열은 기존 열 뒤에 붙인다.
    공식 저주 효과가 참조하는 상태(STATUS_BURN·STATUS_WEAK)만 추가한다. 제품 Excel은 읽기만 한다."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "cards-common.xlsx",
                                    read_only=True, data_only=True)
    try:
        official = {}
        for name, keep in (("CardDef", lambda i: i in OFFICIAL_CURSE_IDS),
                           ("EffectDef", lambda i: str(i).startswith("EFF.CUR_"))):
            header, rows = _sheet_rows(source[name])
            official[name] = [{k: v for k, v in zip(header, row) if v is not None}
                              for row in rows if keep(row[header.index("id")])]
            assert len(official[name]) == 5, f"cards-common.xlsx {name} 공식 저주 5행"
    finally:
        source.close()

    def merge(name, replace, append):
        sheet = book[name]
        header, rows = _sheet_rows(sheet)
        for row in replace + append:
            header += [key for key in row if key not in header]
        records = [dict(zip(header, row)) for row in rows]
        by_id = {row["id"]: row for row in replace}
        records = [by_id.get(rec["id"], rec) for rec in records]
        assert sum(rec["id"] in by_id for rec in records) == len(by_id), f"{name} 교체 대상 누락"
        existing = {rec["id"] for rec in records}
        records += [row for row in append if row["id"] not in existing]
        index = book.sheetnames.index(name)
        book.remove(sheet)
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for rec in records:
            sheet.append([rec.get(key) for key in header])

    merge("CardDef", official["CardDef"], [])
    merge("EffectDef", [], official["EffectDef"])
    merge("StatusDef", [], [dict(id=sid, displayName=sid, kind=kind) for sid, kind in OFFICIAL_CURSE_STATUSES])


def apply_official_common_monster_fixture(book):
    """IMP-040E FIX-06: 공식 검증 경로(Official 문맥) 테스트 전용. 공식 전체 카탈로그는 공용 몬스터 7종·특성 4종이 필수다.
    승인된 monsters-common.xlsx의 AllyMonsterDef 7행·EffectDef 4행과 cards-common.xlsx의 공용 몬스터 카드 7행을 그대로 적용한다.
    합성 몬스터 RD15_M_N77~N83과 그 카드 RD15_C_M077~M083을 같은 자리에서 교체하므로 몬스터 100·카드 192 수량이 유지된다.
    C# Imp040eCommonMonsterDataContractTests.ApplyOfficialCommonMonsters와 같은 규칙이다. 제품 Excel은 읽기만 한다."""
    staging = REPO / "DarkLegion" / "CatalogStaging"
    official = {}
    for file, name, keep in (("monsters-common.xlsx", "AllyMonsterDef", lambda r: True),
                             ("monsters-common.xlsx", "EffectDef", lambda r: True),
                             ("cards-common.xlsx", "CardDef", lambda r: r.get("kind") == "Monster")):
        source = openpyxl.load_workbook(staging / file, read_only=True, data_only=True)
        try:
            header, rows = _sheet_rows(source[name])
            official[name] = [rec for rec in ({k: v for k, v in zip(header, row) if v is not None} for row in rows) if keep(rec)]
        finally:
            source.close()
    assert [len(official[n]) for n in ("AllyMonsterDef", "EffectDef", "CardDef")] == [7, 4, 7], "공용 몬스터 원본 행 수"

    def rewrite(name, replacements, append=()):
        sheet = book[name]
        header, rows = _sheet_rows(sheet)
        for row in list(replacements.values()) + list(append):
            header += [key for key in row if key not in header]
        records = [dict(zip(header, row)) for row in rows]
        assert all(any(rec["id"] == old for rec in records) for old in replacements), f"{name} 교체 대상 누락"
        records = [replacements.get(rec["id"], rec) for rec in records] + list(append)
        index = book.sheetnames.index(name)
        book.remove(sheet)
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for rec in records:
            sheet.append([rec.get(key) for key in header])

    rewrite("AllyMonsterDef", {f"RD15_M_N{77 + i:02}": row for i, row in enumerate(official["AllyMonsterDef"])})
    rewrite("CardDef", {f"RD15_C_M{77 + i:03}": row for i, row in enumerate(official["CardDef"])})
    rewrite("EffectDef", {}, official["EffectDef"])


OFFICIAL_ENEMY_STATUSES = (("STATUS_POISON", "Poison"), ("STATUS_WEAK", "Weak"), ("STATUS_BIND", "Bind"), ("STATUS_VULNERABLE", "Vulnerable"))


def official_enemy_rows():
    """승인된 enemies.xlsx의 EnemyDef 20행·EffectDef 6행 (빈 칸 제외)."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "enemies.xlsx", read_only=True, data_only=True)
    try:
        out = {}
        for name in ("EnemyDef", "EffectDef"):
            header, rows = _sheet_rows(source[name])
            out[name] = [{k: v for k, v in zip(header, row) if v is not None} for row in rows]
    finally:
        source.close()
    assert [len(out[n]) for n in ("EnemyDef", "EffectDef")] == [20, 6], "enemies.xlsx 원본 행 수"
    return out


def apply_official_enemy_fixture(book):
    """IMP-041A (RD-18 §6.12): 공식 검증 경로(Official 문맥) 테스트 전용. 공식 전체 카탈로그는 일반·정예 적 20종·적 효과 6종이 필수다.
    합성 일반 적 RD16-N01~N15·합성 정예 RD16-E01~E05를 같은 층·순번의 공식 적(RD16-N{층}{순번}·RD16-L{층})으로 같은 자리에서 바꾸고
    EncounterDef enemyIds도 같이 바꾼다. 합성 보스 RD16-B01~B05는 IMP-041B까지 유지한다 (EnemyDef 25 유지).
    C# Imp041aEnemyDataContractTests.ApplyOfficialEnemies와 같은 규칙이다. 제품 Excel은 읽기만 한다."""
    official = official_enemy_rows()
    by_id = {row["id"]: row for row in official["EnemyDef"]}
    mapping = {}
    for floor in range(1, 6):
        for n in range(1, 4):
            mapping[f"RD16-N{(floor - 1) * 3 + n:02}"] = f"RD16-N{floor}{n}"
        mapping[f"RD16-E{floor:02}"] = f"RD16-L{floor}"

    def rewrite(name, transform, append=()):
        sheet = book[name]
        header, rows = _sheet_rows(sheet)
        records = [transform(dict(zip(header, row))) for row in rows] + [dict(r) for r in append]
        for rec in records:
            header += [key for key in rec if key not in header]
        index = book.sheetnames.index(name)
        book.remove(sheet)
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for rec in records:
            sheet.append([rec.get(key) for key in header])

    rewrite("EnemyDef", lambda rec: dict(by_id[mapping[rec["id"]]]) if rec["id"] in mapping else rec)

    def encounter(rec):
        for field in ("enemyIds", "queueEnemyIds"):
            if isinstance(rec.get(field), str):
                rec[field] = json.dumps([mapping.get(x, x) for x in json.loads(rec[field])])
        return rec
    rewrite("EncounterDef", encounter)
    rewrite("EffectDef", lambda rec: rec, official["EffectDef"])
    existing = {row[0] for row in book["StatusDef"].iter_rows(min_row=2, values_only=True)}
    rewrite("StatusDef", lambda rec: rec,
            [dict(id=sid, displayName=sid, kind=kind) for sid, kind in OFFICIAL_ENEMY_STATUSES if sid not in existing])


def official_boss_rows():
    """승인된 bosses.xlsx의 EnemyDef 5행·BossPatternDef 5행·EffectDef 2행 (빈 칸 제외)."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "bosses.xlsx", read_only=True, data_only=True)
    try:
        out = {}
        for name in ("EnemyDef", "BossPatternDef", "EffectDef"):
            header, rows = _sheet_rows(source[name])
            out[name] = [{k: v for k, v in zip(header, row) if v is not None} for row in rows]
    finally:
        source.close()
    assert [len(out[n]) for n in ("EnemyDef", "BossPatternDef", "EffectDef")] == [5, 5, 2], "bosses.xlsx 원본 행 수"
    return out


def apply_official_boss_fixture(book):
    """IMP-041B (RD-18 §6.13): 공식 검증 경로(Official 문맥) 테스트 전용. 공식 전체 카탈로그는 보스 5종·패턴 5종·효과 2종이 필수다.
    합성 보스 RD16-B01~B05·합성 패턴 BP.F1~F5를 승인 bosses.xlsx 원본 행으로 같은 자리에서 바꾸고
    EncounterDef enemyIds도 공식 보스 ID로 바꾼다 (EnemyDef 25·BossPatternDef 5 유지).
    C# Imp041bBossDataContractTests.ApplyOfficialBosses와 같은 규칙이다. 제품 Excel은 읽기만 한다."""
    official = official_boss_rows()
    boss_by_id = {row["id"]: row for row in official["EnemyDef"]}
    pat_by_id = {row["id"]: row for row in official["BossPatternDef"]}
    boss_map = {f"RD16-B{f:02}": f"RD16-B{f}" for f in range(1, 6)}
    pat_map = {f"BP.F{f}": f"BP.BOSS.B{f}" for f in range(1, 6)}

    def rewrite(name, transform, append=()):
        sheet = book[name]
        header, rows = _sheet_rows(sheet)
        records = [transform(dict(zip(header, row))) for row in rows] + [dict(r) for r in append]
        header = []
        for rec in records:
            header += [key for key in rec if key not in header]
        index = book.sheetnames.index(name)
        book.remove(sheet)
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for rec in records:
            sheet.append([rec.get(key) for key in header])

    rewrite("EnemyDef", lambda rec: dict(boss_by_id[boss_map[rec["id"]]]) if rec["id"] in boss_map else rec)
    rewrite("BossPatternDef", lambda rec: dict(pat_by_id[pat_map[rec["id"]]]) if rec["id"] in pat_map else rec)

    def encounter(rec):
        for field in ("enemyIds", "queueEnemyIds"):
            if isinstance(rec.get(field), str):
                rec[field] = json.dumps([boss_map.get(x, x) for x in json.loads(rec[field])])
        return rec
    rewrite("EncounterDef", encounter)
    existing_eff = {row[0] for row in book["EffectDef"].iter_rows(min_row=2, values_only=True)}
    rewrite("EffectDef", lambda rec: rec, [r for r in official["EffectDef"] if r["id"] not in existing_eff])


def apply_official_encounter_fixture(book):
    """IMP-041C (RD-18 §6.14): 공식 검증 경로(Official 문맥) 테스트 전용. 공식 전체 카탈로그는 인카운터 25종의 정확한 행이 필수다.
    합성 EncounterDef 25행(공식 ENC ID·합성 구성)을 승인 encounters.xlsx 원본 행으로 같은 ID 자리에서 바꾼다 (EncounterDef 25 유지, FIX-06).
    C# Imp041cEncounterDataContractTests.ApplyOfficialEncounters와 같은 규칙이다. 제품 Excel은 읽기만 한다."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "encounters.xlsx", read_only=True, data_only=True)
    try:
        header, rows = _sheet_rows(source["EncounterDef"])
        official = {row[0]: dict(zip(header, row)) for row in rows}
    finally:
        source.close()
    assert len(official) == 25, "encounters.xlsx 원본 행 수"
    sheet = book["EncounterDef"]
    _, old_rows = _sheet_rows(sheet)
    assert sorted(r[0] for r in old_rows) == sorted(official), "합성 fixture EncounterDef ID = 공식 25종"
    index = book.sheetnames.index("EncounterDef")
    book.remove(sheet)
    sheet = book.create_sheet("EncounterDef", index)
    sheet.append(header)
    for row in old_rows:
        rec = official[row[0]]
        sheet.append([rec[k] for k in header])


def apply_official_run_event_fixture(book):
    """IMP-043B (RD-18 §6.16): 공식 검증 경로(Official 문맥) 테스트 전용. 공식 전체 카탈로그는 이벤트 8종·칸 템플릿 45칸의 정확한 행이 필수다.
    합성 EventDef(피의 제단 1행)·MapSlotTemplate 45칸(1층 P6 Shop·P3/P4 Event 합성)을 승인 run-events.xlsx 원본 시트로 바꾼다
    (EventDef 1 → 8, MapSlotTemplate 45 유지). C# Imp043bRunEventDataContractTests.ApplyOfficialRunEvents와 같은 규칙이다. 제품 Excel은 읽기만 한다."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "run-events.xlsx", read_only=True, data_only=True)
    try:
        sheets = {name: _sheet_rows(source[name]) for name in ("EventDef", "MapSlotTemplate")}
    finally:
        source.close()
    assert len(sheets["EventDef"][1]) == 8 and len(sheets["MapSlotTemplate"][1]) == 45, "run-events.xlsx 원본 행 수"
    for name, (header, rows) in sheets.items():
        index = book.sheetnames.index(name)
        book.remove(book[name])
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for row in rows:
            sheet.append(row)


def apply_official_starter_relic_fixture(book):
    """IMP-109 (PD-REV-01 A, D-113·D-114): 공식 검증 경로(Official 문맥) 테스트 전용.
    relics.xlsx의 시작 유물 4행(RD17-S01~S04)과 효과 4행(EFF.RELIC.S01~S04)을 적용한다."""
    source = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "relics.xlsx", read_only=True, data_only=True)
    try:
        r_hdr, r_rows = _sheet_rows(source["RelicDef"])
        e_hdr, e_rows = _sheet_rows(source["EffectDef"])
        starter_relics = [{k: v for k, v in zip(r_hdr, row) if v is not None} for row in r_rows if row[r_hdr.index("kind")] == "Starter"]
        starter_effects = [{k: v for k, v in zip(e_hdr, row) if v is not None} for row in e_rows if str(row[e_hdr.index("id")]).startswith("EFF.RELIC.S")]
    finally:
        source.close()
    assert len(starter_relics) == 4 and len(starter_effects) == 4, "relics.xlsx 시작 유물 4행·효과 4행"

    def rewrite(name, replace_by_id, append=()):
        sheet = book[name]
        header, rows = _sheet_rows(sheet)
        records = [dict(zip(header, row)) for row in rows]
        records = [dict(replace_by_id[rec["id"]]) if rec["id"] in replace_by_id else rec for rec in records] + [dict(r) for r in append]
        for rec in records:
            header += [key for key in rec if key not in header]
        index = book.sheetnames.index(name)
        book.remove(sheet)
        sheet = book.create_sheet(name, index)
        sheet.append(header)
        for rec in records:
            sheet.append([rec.get(key) for key in header])

    rewrite("RelicDef", {r["id"]: r for r in starter_relics})
    existing_eff = {row[0] for row in book["EffectDef"].iter_rows(min_row=2, values_only=True)}
    rewrite("EffectDef", {}, [r for r in starter_effects if r["id"] not in existing_eff])


def fill_official_effects(book, total=209):
    """IMP-109: 공식 EffectDef는 정확히 209행이다(205 + 시작 유물 효과 4). 합성 카탈로그의 모자란 행을 채운다."""
    sheet = book["EffectDef"]
    header, rows = _sheet_rows(sheet)
    for i in range(1, total - len(rows) + 1):
        record = {"id": f"EFF.FILL.{i:03}", "displayName": f"합성 효과 {i}", "kind": "Damage"}
        sheet.append([record.get(key) for key in header])


def write_official_fixture(path, change=lambda book: None):
    """write_fixture(레거시 원본, 계약 그대로)의 복사본에 공식 저주·공용 몬스터·적·보스·인카운터·이벤트·칸·시작 유물 계약을 적용한 뒤 테스트별 변경을 적용한다."""
    def official_then_change(book):
        apply_official_curse_fixture(book)
        apply_official_common_monster_fixture(book)
        apply_official_enemy_fixture(book)
        apply_official_boss_fixture(book)
        apply_official_encounter_fixture(book)
        apply_official_run_event_fixture(book)
        apply_official_starter_relic_fixture(book)
        change(book)
        fill_official_effects(book)
    write_fixture(path, official_then_change)


class CatalogExportTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.workbook = self.root / "fixture.xlsx"
        self.output = self.root / "json"

    def invoke(self, *args, output=None):
        return subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook),
             "--out", str(output or self.output), *args],
            capture_output=True, text=True, encoding="utf-8", timeout=120, env=ENV,
        )

    def test_missing_workbook_does_not_create_output(self):
        result = self.invoke()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("fixture.xlsx", result.stderr)
        self.assertFalse(self.output.exists())

    def test_mapping_order_optional_fields_and_deterministic_bytes(self):
        write_official_fixture(self.workbook)
        first = self.invoke()
        self.assertEqual(first.returncode, 0, first.stderr)
        files = {f.name: f.read_bytes() for f in self.output.glob("*.json")}
        self.assertEqual(set(files), {f"{name}.json" for name in TABLES})
        other = self.root / "other"
        second = self.invoke(output=other)
        self.assertEqual(second.returncode, 0, second.stderr)
        self.assertEqual(files, {f.name: f.read_bytes() for f in other.glob("*.json")})
        self.assertTrue(all(payload.endswith(b"\n") and b"\r" not in payload for payload in files.values()))
        doc = json.loads(files["CardDef.json"])
        self.assertEqual(doc["source"], "fixture.xlsx/CardDef")
        self.assertEqual(doc["rows"][0], dict(classId="CLASS.NEC", cost=1, displayName="시험 RD15_C_M001",
                                             id="RD15_C_M001", kind="Monster", monsterId="RD15_M_N01"))
        self.assertEqual(list(doc["rows"][0]), sorted(doc["rows"][0]))
        self.assertEqual(doc["rows"][1]["id"], "RD15_C_M002")
        encounter = json.loads(files["EncounterDef.json"])["rows"][0]
        self.assertEqual((encounter["enemyIds"], encounter["queueEnemyIds"]), (["RD16-N11"], []))  # IMP-041A 공식 적 적용

    def test_validation_errors_keep_previous_output_even_in_check(self):
        self.output.mkdir()
        existing = self.output / "ClassDef.json"
        existing.write_bytes(b"previous")
        for marker, change in [
            ("필수 시트 누락", lambda b: b.remove(b["CardDef"])),
            ("필수 필드 누락", lambda b: setattr(b["CardDef"]["A1"], "value", "unknown")),
            ("DuplicateId", lambda b: setattr(b["CardDef"]["A3"], "value", "RD15_C_M001")),
            ("MissingReference", lambda b: setattr(b["CardDef"]["F2"], "value", "RD15_M_MISSING")),
            ("ReferenceKindMismatch", lambda b: setattr(b["CardDef"]["F2"], "value", "EFF.DMG")),
            ("InvalidType", lambda b: setattr(b["CardDef"]["E2"], "value", "1")),
            ("CountInvariantViolation", lambda b: b["CardDef"].delete_rows(2)),
            ("Excel 수식 또는 오류", lambda b: setattr(b["CardDef"]["B2"], "value", "#REF!")),
            ("Excel 수식 또는 오류", lambda b: setattr(b["CardDef"]["G2"], "value", "=1/0")),
        ]:
            with self.subTest(error=marker):
                write_official_fixture(self.workbook, change)
                for flag in ((), ("--check",)):
                    result = self.invoke(*flag)
                    self.assertNotEqual(result.returncode, 0, result.stdout)
                    self.assertIn(marker, result.stderr)
                self.assertEqual(list(self.output.iterdir()), [existing])
                self.assertEqual(existing.read_bytes(), b"previous")

    def test_check_is_read_only_for_current_missing_and_mismatched_output(self):
        write_official_fixture(self.workbook)
        self.assertNotEqual(self.invoke("--check").returncode, 0)
        self.assertFalse(self.output.exists())
        result = self.invoke()
        self.assertEqual(result.returncode, 0, result.stderr)
        class_file = self.output / "ClassDef.json"
        before = class_file.stat().st_mtime_ns
        self.assertEqual(self.invoke("--check").returncode, 0)
        self.assertEqual(class_file.stat().st_mtime_ns, before)
        class_file.write_bytes(b"mismatch")
        (self.output / "CardDef.json").unlink()
        result = self.invoke("--check")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("[STALE] CardDef.json", result.stdout)
        self.assertIn("[STALE] ClassDef.json", result.stdout)
        self.assertEqual(class_file.read_bytes(), b"mismatch")
        self.assertFalse((self.output / "CardDef.json").exists())

    def test_legacy_32_outputs_remain_separate_and_unchanged(self):
        default_output = REPO / "DarkLegion" / "DesignData"
        self.assertNotEqual(self.invoke(output=default_output).returncode, 0)
        legacy = self.root / "legacy"
        result = subprocess.run([sys.executable, str(EXPORTER), "--out", str(legacy)],
                                capture_output=True, text=True, encoding="utf-8", env=ENV, timeout=120)
        self.assertEqual(result.returncode, 0, result.stderr)
        files = list(legacy.glob("*.json"))
        self.assertEqual(len(files), 32)
        for path in files:
            self.assertEqual(path.read_text(encoding="utf-8"),
                             (default_output / path.name).read_text(encoding="utf-8"))
        self.assertFalse((legacy / "ClassDef.json").exists())

    def test_legacy_export_does_not_depend_on_working_directory(self):
        """PM-CHECK-05: tools 폴더에서 실행해도 check_design.py가 저장소 기준 docs/design을 읽는다."""
        legacy = self.root / "legacy-from-tools"
        result = subprocess.run([sys.executable, str(EXPORTER), "--out", str(legacy)], cwd=str(EXPORTER.parent),
                                capture_output=True, text=True, encoding="utf-8", env=ENV, timeout=120)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(len(list(legacy.glob("*.json"))), 32)


def snapshot(directory):
    """링크는 따라가지 않고 이름·종류·바이트·수정 시각을 기록한다."""
    result = {}
    for path in sorted(directory.iterdir()):
        if path.is_symlink() or path.is_junction():
            result[path.name] = ("link", os.readlink(path))
        elif path.is_dir():
            result[path.name] = ("dir", snapshot(path))
        else:
            result[path.name] = ("file", path.read_bytes(), path.stat().st_mtime_ns)
    return result


class CoreLoaderCompatibilityTests(unittest.TestCase):
    """IMP-037B: IMP-037A가 게시한 디렉터리를 Core 로더(OfficialCatalogLoader.LoadDirectory)가 그대로 읽는다."""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.workbook = self.root / "fixture.xlsx"
        self.output = self.root / "json"

    def export(self, change=lambda book: None):
        write_official_fixture(self.workbook, change)
        result = subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook), "--out", str(self.output)],
            capture_output=True, text=True, encoding="utf-8", timeout=180, env=ENV,
        )
        self.assertEqual(result.returncode, 0, result.stderr)

    def load(self):
        result = subprocess.run(
            ["dotnet", "run", "--project", str(export_game_data.VALIDATOR), "--verbosity", "quiet",
             "--", "--dir", str(self.output)],
            capture_output=True, text=True, encoding="utf-8", timeout=180,
        )
        return result.returncode, json.loads(result.stdout), result.stderr

    def test_core_loader_reads_exporter_output_and_links_effects(self):
        self.export()
        code, report, stderr = self.load()
        self.assertEqual(code, 0, stderr)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["tables"]["CardDef"], 192)
        self.assertEqual(len(report["tables"]), 16)
        # 공식 저주 effectId 5 추가 (108 → 113), IMP-040E 4 (113 → 117), IMP-041A 7 (117 → 124),
        # IMP-041B: 레거시 BP.F1~F5(5) → 공식 BP.BOSS.B1~B5(중첩 effectId 3 + phase2EffectId 1 + handlerId 5 + phaseHandlerId 1 = 10) 교체 (124 → 129)
        self.assertEqual(report["effectLinks"], 129 + 10 + 4)  # IMP-093: +10, IMP-109: 시작 유물 4 -> 143
        self.assertEqual(report["handlerIds"], ["BossPhase", "CreateBattleCurse", "Execute"])

    def test_composite_start_skill_round_trips_through_official_exporter_and_loader(self):
        staging = openpyxl.load_workbook(REPO / "DarkLegion" / "CatalogStaging" / "classes.xlsx", read_only=True)
        try:
            rows, _ = export_game_data.catalog_rows(staging["EffectDef"], "classes.xlsx/EffectDef")
            light = next(row for row in rows if row["id"] == "EFF.HOL.LIGHT")
        finally:
            staging.close()

        def with_light(book):
            effects = book["EffectDef"]
            header = [cell.value for cell in effects[1]]
            effects.cell(1, len(header) + 1, "branches")
            record = dict(light, branches=json.dumps(light["branches"]))
            effects.append([record.get(name) for name in header + ["branches"]])
            cards = book["CardDef"]
            fields = [cell.value for cell in cards[1]]
            for row in cards.iter_rows(min_row=2):
                if row[fields.index("id")].value == "RD15_C_S001":
                    row[fields.index("effectId")].value = light["id"]
                    # 신성한 빛은 전투 중 회복 단계를 가지므로 HOL 카드만 참조한다 (RD-08 §4.1·P03, IMP-039A PM-CHECK-01).
                    row[fields.index("classId")].value = "CLASS.HOL"
                    break

        self.export(with_light)
        exported = json.loads((self.output / "EffectDef.json").read_text(encoding="utf-8"))
        effect = next(row for row in exported["rows"] if row["id"] == light["id"])
        self.assertEqual(effect, light)
        self.assertEqual([branch["steps"] for branch in effect["branches"]],
                         [[{"op": "Shield", "amount": 3}], [{"op": "Heal", "amount": 4}]])
        code, report, stderr = self.load()
        self.assertEqual(code, 0, stderr)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["effectLinks"], 129 + 10 + 4)  # IMP-093: +10, IMP-109: 시작 유물 4 -> 143

    def test_core_loader_links_handler_id_from_exporter_output(self):
        def sacrifice_monster(book):
            sheet = book["CardDef"]
            header = [cell.value for cell in sheet[1]]
            # FIX-04: companionEffectId 별칭 금지. 희생+추가효과는 몬스터 monsterId(소환)만 승인.
            for row in sheet.iter_rows(min_row=2):
                if row[header.index("id")].value == "RD15_C_M001":
                    row[header.index("effectId")].value = "Sacrifice"
                    row[header.index("classId")].value = "CLASS.NEC"
        self.export(sacrifice_monster)
        code, report, stderr = self.load()
        self.assertEqual(code, 0, stderr)
        # 공식 저주 5 (109 → 114), IMP-040E 4 (114 → 118), IMP-041A 7 (118 → 125), IMP-041B +5 (125 → 130)
        self.assertEqual(report["effectLinks"], 130 + 10 + 4)  # IMP-093: +10, IMP-109: 시작 유물 4 -> 144
        self.assertEqual(report["handlerIds"], ["BossPhase", "CreateBattleCurse", "Execute", "Sacrifice"])

    def test_f19_enemy_fields_survive_excel_json_core_and_f20_curse_handler_links(self):
        """IMP-041A F19·F20: 새 EnemyDef 스칼라 필드와 EFF.ENE 효과가 Excel→JSON→Core로 그대로 전달되고,
        curseEffectId는 HandlerId로만 연결된다."""
        official = official_enemy_rows()
        self.export()
        enemies = {row["id"]: row for row in json.loads((self.output / "EnemyDef.json").read_text(encoding="utf-8"))["rows"]}
        effects = {row["id"]: row for row in json.loads((self.output / "EffectDef.json").read_text(encoding="utf-8"))["rows"]}
        for row in official["EnemyDef"]:
            self.assertEqual(enemies[row["id"]], row, row["id"])
        for row in official["EffectDef"]:
            self.assertEqual(effects[row["id"]], row, row["id"])
        self.assertEqual({k: enemies["RD16-L3"][k] for k in ("curseEffectId", "curseCardId", "curseCount", "curseActionStep")},
                         {"curseEffectId": "CreateBattleCurse", "curseCardId": "CUR_001", "curseCount": 1, "curseActionStep": 2})
        self.assertEqual(effects["EFF.ENE.L4"]["floorEffectId"], "FD.CRUSADE_PRESSURE")
        self.assertEqual(sorted(enemies), sorted([r["id"] for r in official["EnemyDef"]] + [f"RD16-B{f}" for f in range(1, 6)]))
        code, report, stderr = self.load()
        self.assertEqual(code, 0, stderr)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["tables"]["EnemyDef"], 25)
        self.assertIn("CreateBattleCurse", report["handlerIds"])

        def bad_handler(book):
            sheet = book["EnemyDef"]
            header = [cell.value for cell in sheet[1]]
            for row in sheet.iter_rows(min_row=2):
                if row[header.index("id")].value == "RD16-L3":
                    row[header.index("curseEffectId")].value = "NotAHandler"
        write_official_fixture(self.workbook, bad_handler)
        result = subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook), "--out", str(self.root / "bad")],
            capture_output=True, text=True, encoding="utf-8", timeout=180, env=ENV,
        )
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertIn("curseEffectId", result.stderr)
        self.assertFalse((self.root / "bad").exists())

    def test_imp041b_boss_steps_and_handlers_round_trip_excel_json_core(self):
        """IMP-041B FIX-08·PM-03: bosses.xlsx의 5보스·5패턴(50단계 steps[])·2효과가 임시 출력 Excel→JSON→Core로
        순서·자료형·HandlerId 3종 손실 없이 전달된다."""
        bosses = official_boss_rows()
        self.export()
        patterns = {row["id"]: row for row in json.loads((self.output / "BossPatternDef.json").read_text(encoding="utf-8"))["rows"]}
        effects = {row["id"]: row for row in json.loads((self.output / "EffectDef.json").read_text(encoding="utf-8"))["rows"]}
        self.assertEqual(sorted(patterns), [f"BP.BOSS.B{f}" for f in range(1, 6)])
        self.assertEqual(sum(len(p["steps"]) for p in patterns.values()), 50)
        self.assertEqual(patterns["BP.BOSS.B5"]["phaseHandlerId"], "BossPhase")
        self.assertEqual(patterns["BP.BOSS.B5"]["steps"][3]["effectId"], "EFF.BOSS.B5_AOE")
        self.assertIs(patterns["BP.BOSS.B5"]["steps"][3]["discardIfPhasePassed"], True)
        for row in bosses["EffectDef"]:
            self.assertEqual(effects[row["id"]], row, row["id"])
        code, report, stderr = self.load()
        self.assertEqual(code, 0, stderr)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["tables"]["BossPatternDef"], 5)
        self.assertEqual(report["handlerIds"], ["BossPhase", "CreateBattleCurse", "Execute"])

    def test_core_loader_rejects_directory_with_foreign_file(self):
        self.export()
        (self.output / "Cards_Master.json").write_text('{"source": "legacy", "rows": []}\n', encoding="utf-8")
        code, report, _ = self.load()
        self.assertEqual(code, 1)
        self.assertIsNone(report["tables"])
        self.assertIn("UnsupportedContent", {error["Kind"] for error in report["errors"]})


def make_junction(link, target):
    if os.name != "nt":
        raise unittest.SkipTest("정션은 Windows 전용")
    result = subprocess.run(["cmd", "/c", "mklink", "/J", str(link), str(target)],
                            capture_output=True, text=True)
    if result.returncode:
        raise unittest.SkipTest(f"정션 생성 불가: {result.stdout}{result.stderr}")


def make_symlink(link, target, directory=False):
    try:
        os.symlink(target, link, target_is_directory=directory)
    except (OSError, NotImplementedError) as error:
        raise unittest.SkipTest(f"심볼릭 링크 생성 불가: {error}")


class CatalogCheckForeignEntryTests(unittest.TestCase):
    """FIX-01: 공식 16종 JSON 이외의 항목이 있으면 --check와 게시 모두 실패하고 출력은 그대로다."""

    @classmethod
    def setUpClass(cls):
        temporary = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temporary.cleanup)
        cls.root = pathlib.Path(temporary.name)
        cls.workbook = cls.root / "fixture.xlsx"
        write_official_fixture(cls.workbook)
        cls.reference = cls.root / "reference"
        result = cls.run_cli(cls.reference)
        assert result.returncode == 0, result.stderr
        cls.outside = cls.root / "outside"
        cls.outside.mkdir()
        (cls.outside / "target.json").write_bytes(b"outside")

    @classmethod
    def run_cli(cls, output, *args):
        return subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(cls.workbook),
             "--out", str(output), *args],
            capture_output=True, text=True, encoding="utf-8", timeout=120, env=ENV,
        )

    def setUp(self):
        self.output = self.root / f"out-{self._testMethodName}"
        shutil.copytree(self.reference, self.output)
        self.addCleanup(self.remove_output)
        self.assertEqual(self.run_cli(self.output, "--check").returncode, 0)

    def remove_output(self):
        for path in self.output.iterdir():
            if path.is_junction() or path.is_symlink() and path.is_dir():
                os.rmdir(path)  # 링크만 지우고 대상은 건드리지 않는다
            elif path.is_symlink():
                path.unlink()
        shutil.rmtree(self.output)

    def assert_rejected(self, *names):
        before = snapshot(self.output)
        outside = snapshot(self.outside)
        for flag in (("--check",), ()):
            with self.subTest(flag=flag):
                result = self.run_cli(self.output, *flag)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertIn("카탈로그 전용 파일 이외의 항목", result.stderr)
                for name in names:
                    self.assertIn(name, result.stderr)
                self.assertNotIn("validated", result.stdout)
                self.assertEqual(snapshot(self.output), before)
                self.assertEqual(snapshot(self.outside), outside)
        leftovers = [p.name for p in self.output.parent.iterdir()
                     if p.name.startswith(".catalog-") or p.name.endswith(".catalog-lock")]
        self.assertEqual(leftovers, [])

    def test_extra_regular_files(self):
        (self.output / "notes.txt").write_bytes(b"memo")
        (self.output / ".gitkeep").write_bytes(b"")
        (self.output / "Extra.json").write_bytes(b"{}")
        self.assert_rejected("notes.txt", ".gitkeep", "Extra.json")

    def test_extra_directory(self):
        (self.output / "nested").mkdir()
        (self.output / "nested" / "CardDef.json").write_bytes(b"{}")
        self.assert_rejected("nested")

    def test_directory_with_official_name(self):
        official = self.output / "CardDef.json"
        official.unlink()
        official.mkdir()
        self.assert_rejected("CardDef.json")

    def test_symlink_to_identical_official_file(self):
        official = self.output / "ClassDef.json"
        copy = self.outside / "ClassDef.json"
        shutil.copyfile(official, copy)
        self.addCleanup(copy.unlink)
        official.unlink()
        make_symlink(official, copy)
        self.assert_rejected("ClassDef.json")

    def test_extra_symlink_file(self):
        make_symlink(self.output / "Link.json", self.outside / "target.json")
        self.assert_rejected("Link.json")

    def test_extra_junction(self):
        make_junction(self.output / "junction", self.outside)
        self.assert_rejected("junction")

    def test_clean_catalog_check_still_passes_after_removal(self):
        extra = self.output / "notes.txt"
        extra.write_bytes(b"memo")
        self.assertEqual(self.run_cli(self.output, "--check").returncode, 1)
        extra.unlink()
        result = self.run_cli(self.output, "--check")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(result.stdout, "")


def catalog_documents(tag):
    return {f"{name}.json": f"{{\"{tag}\": \"{name}\"}}\n".encode() for name in TABLES}


class PublishCatalogRecoveryTests(unittest.TestCase):
    """FIX-02: 출력 교체 실패 시 데이터 보존 계약. 실패는 Path.rename/write_bytes 대체로만 주입한다."""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.parent = pathlib.Path(temporary.name)
        self.output = self.parent / "catalog"
        self.old = catalog_documents("old")
        self.new = catalog_documents("new")
        export_game_data.publish_catalog(self.output, self.old)
        self.assert_catalog(self.output, self.old)
        self.lock = self.parent / ".catalog.catalog-lock"

    def assert_catalog(self, directory, documents):
        self.assertTrue(directory.is_dir() and not directory.is_symlink())
        self.assertEqual({p.name: p.read_bytes() for p in directory.iterdir()}, documents)
        self.assertTrue(all(p.is_file() for p in directory.iterdir()))

    def temporaries(self):
        return sorted(p.name for p in self.parent.iterdir() if p.name != "catalog")

    def fail_rename(self, *rules):
        """rules: (원본 이름, 대상 이름) 조합의 rename만 OSError로 바꾼다."""
        original = pathlib.Path.rename
        calls = []

        def rename(path, target):
            key = (pathlib.Path(path).name, pathlib.Path(target).name)
            calls.append(key)
            if key in rules:
                raise OSError(f"주입된 실패: {key}")
            return original(path, target)
        patcher = mock.patch.object(pathlib.Path, "rename", rename)
        patcher.start()
        self.addCleanup(patcher.stop)
        return calls

    def test_swap_failure_restores_previous_catalog(self):
        calls = self.fail_rename(("new", "catalog"))
        with self.assertRaisesRegex(OSError, "주입된 실패"):
            export_game_data.publish_catalog(self.output, self.new)
        self.assertEqual(calls, [("catalog", "previous"), ("new", "catalog"), ("previous", "catalog")])
        self.assert_catalog(self.output, self.old)
        self.assertEqual(self.temporaries(), [])

    def test_restore_failure_preserves_backup_in_reported_location(self):
        self.fail_rename(("new", "catalog"), ("previous", "catalog"))
        with self.assertRaises(OSError) as raised:
            export_game_data.publish_catalog(self.output, self.new)
        message = str(raised.exception)
        self.assertIn("이전 정상 카탈로그를 복원할 수 없습니다", message)
        backup = pathlib.Path(message.split("보존 위치: ", 1)[1])
        self.assertEqual(backup.name, "previous")
        self.assertEqual(backup.parent.parent, self.parent)
        self.assert_catalog(backup, self.old)
        self.assertEqual(sorted(p.name for p in backup.parent.iterdir()), ["previous"])
        self.assertFalse(self.output.exists())
        self.assertFalse(self.lock.exists())
        self.assertEqual(self.temporaries(), [backup.parent.name])
        mock.patch.stopall()
        backup.rename(self.output)
        self.assert_catalog(self.output, self.old)

    def test_backup_move_failure_leaves_output_untouched(self):
        before = snapshot(self.output)
        self.fail_rename(("catalog", "previous"))
        with self.assertRaisesRegex(OSError, "주입된 실패"):
            export_game_data.publish_catalog(self.output, self.new)
        self.assertEqual(snapshot(self.output), before)
        self.assertEqual(self.temporaries(), [])

    def test_staging_write_failure_leaves_output_untouched(self):
        before = snapshot(self.output)
        original = pathlib.Path.write_bytes
        count = []

        def write_bytes(path, data):
            count.append(path.name)
            if len(count) == 3:
                raise OSError("주입된 쓰기 실패")
            return original(path, data)
        with mock.patch.object(pathlib.Path, "write_bytes", write_bytes):
            with self.assertRaisesRegex(OSError, "주입된 쓰기 실패"):
                export_game_data.publish_catalog(self.output, self.new)
        self.assertEqual(snapshot(self.output), before)
        self.assertEqual(self.temporaries(), [])

    def test_existing_lock_blocks_without_touching_output_or_lock(self):
        before = snapshot(self.output)
        self.lock.mkdir()
        with self.assertRaises(FileExistsError):
            export_game_data.publish_catalog(self.output, self.new)
        self.assertTrue(self.lock.is_dir())
        self.assertEqual(snapshot(self.output), before)
        self.assertEqual(self.temporaries(), [self.lock.name])

    def test_successful_publish_replaces_with_exact_official_set(self):
        export_game_data.publish_catalog(self.output, self.new)
        self.assert_catalog(self.output, self.new)
        self.assertEqual(sorted(p.name for p in self.output.iterdir()),
                         sorted(f"{name}.json" for name in export_game_data.CATALOG_TABLES))
        self.assertEqual(self.temporaries(), [])
        fresh = self.parent / "fresh"
        export_game_data.publish_catalog(fresh, self.new)
        self.assert_catalog(fresh, self.new)
        self.assertEqual(self.temporaries(), ["fresh"])

    def test_symlink_detection_without_os_privilege(self):
        """심볼릭 링크 생성 권한이 없는 환경에서도 linked() 분기를 검증한다."""
        before = snapshot(self.output)
        original = pathlib.Path.is_symlink

        def is_symlink(path):
            return path.name == "ClassDef.json" or original(path)
        with mock.patch.object(pathlib.Path, "is_symlink", is_symlink):
            with self.assertRaisesRegex(ValueError, "ClassDef.json"):
                export_game_data.catalog_entries(self.output, self.old)
            with self.assertRaisesRegex(ValueError, "ClassDef.json"):
                export_game_data.publish_catalog(self.output, self.new)
        self.assertEqual(snapshot(self.output), before)
        self.assertEqual(self.temporaries(), [])

    def test_publish_refuses_foreign_entries_before_staging(self):
        (self.output / "notes.txt").write_bytes(b"memo")
        before = snapshot(self.output)
        with self.assertRaisesRegex(ValueError, "notes.txt"):
            export_game_data.publish_catalog(self.output, self.new)
        self.assertEqual(snapshot(self.output), before)
        self.assertEqual(self.temporaries(), [])


class Fix10EEffectIdsRoundtripTests(unittest.TestCase):
    """FIX-10E: CardDef.effectIds Excel→JSON→Loader 왕복 (합성 fixture만, 공식 콘텐츠 아님)."""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.workbook = self.root / "fixture.xlsx"
        self.output = self.root / "json"
        self.official_xlsx = REPO / "docs" / "design" / "data"
        self.legacy_json = REPO / "DarkLegion" / "DesignData"

    def invoke(self, *args, output=None):
        return subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook),
             "--out", str(output or self.output), *args],
            capture_output=True, text=True, encoding="utf-8", timeout=180, env=ENV,
        )

    def load(self):
        return subprocess.run(
            ["dotnet", "run", "--project", str(export_game_data.VALIDATOR), "--verbosity", "quiet",
             "--", "--dir", str(self.output)],
            capture_output=True, text=True, encoding="utf-8", timeout=180,
        )

    def _set_skill_effect_ids(self, book, effect_ids_json, clear_effect_id=True):
        sheet = book["CardDef"]
        header = [cell.value for cell in sheet[1]]
        if "effectIds" not in header:
            sheet.cell(1, len(header) + 1, "effectIds")
            header = [cell.value for cell in sheet[1]]
        eid_col = header.index("effectId") + 1
        ids_col = header.index("effectIds") + 1
        id_col = header.index("id") + 1
        for row_idx in range(2, sheet.max_row + 1):
            if sheet.cell(row_idx, id_col).value == "RD15_C_S001":
                if clear_effect_id:
                    sheet.cell(row_idx, eid_col).value = None
                sheet.cell(row_idx, ids_col).value = effect_ids_json
                return
        raise AssertionError("RD15_C_S001 not found")

    def test_effect_ids_array_roundtrip_loader_and_check(self):
        before_legacy = {p.name: p.read_bytes() for p in self.legacy_json.glob("*.json")}
        write_official_fixture(self.workbook, lambda b: self._set_skill_effect_ids(b, '["EFF.DMG","EFF.SHIELD"]'))
        result = self.invoke()
        self.assertEqual(result.returncode, 0, result.stderr)
        card = json.loads((self.output / "CardDef.json").read_text(encoding="utf-8"))
        skill = next(row for row in card["rows"] if row["id"] == "RD15_C_S001")
        self.assertEqual(skill["effectIds"], ["EFF.DMG", "EFF.SHIELD"])
        self.assertIsInstance(skill["effectIds"], list)
        self.assertNotIn("effectId", skill)
        self.assertTrue(isinstance(skill["cost"], int))
        load = self.load()
        self.assertEqual(load.returncode, 0, load.stderr)
        report = json.loads(load.stdout)
        self.assertEqual(report["errors"], [])
        check = self.invoke("--check")
        self.assertEqual(check.returncode, 0, check.stderr)
        after_legacy = {p.name: p.read_bytes() for p in self.legacy_json.glob("*.json")}
        self.assertEqual(before_legacy, after_legacy)

    def test_effect_ids_empty_and_bad_json_rejected(self):
        write_official_fixture(self.workbook, lambda b: self._set_skill_effect_ids(b, "[]"))
        self.assertNotEqual(self.invoke().returncode, 0)
        write_official_fixture(self.workbook, lambda b: self._set_skill_effect_ids(b, "not-json"))
        self.assertNotEqual(self.invoke().returncode, 0)
        write_official_fixture(self.workbook, lambda b: self._set_skill_effect_ids(b, '["EFF.NOPE"]'))
        self.assertNotEqual(self.invoke().returncode, 0)

    def test_effect_ids_on_relic_sheet_rejected(self):
        def poison(book):
            sheet = book["RelicDef"]
            sheet.cell(1, sheet.max_column + 1, "effectIds")
            sheet.cell(2, sheet.max_column, '["EFF.SHIELD"]')
        write_official_fixture(self.workbook, poison)
        result = self.invoke()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("CardDef 전용", result.stderr)

    def test_check_fails_when_effect_ids_json_stale(self):
        write_official_fixture(self.workbook, lambda b: self._set_skill_effect_ids(b, '["EFF.DMG","EFF.SHIELD"]'))
        self.assertEqual(self.invoke().returncode, 0)
        card_path = self.output / "CardDef.json"
        doc = json.loads(card_path.read_text(encoding="utf-8"))
        for row in doc["rows"]:
            if row["id"] == "RD15_C_S001":
                row["effectIds"] = ["EFF.SHIELD", "EFF.DMG"]
        card_path.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        result = self.invoke("--check")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("STALE", result.stdout)


class Imp082CompositeExcelJsonCoreTests(unittest.TestCase):
    """IMP-082 PM-FIX-01 FIX-02: 실제 staging Excel 17개 전체 → 공식 exporter(--catalog) → JSON → Core Composite F6~F9 왕복.
    합친 임시 통합본은 테이블별 열 합집합·값 그대로이며 제품 Excel·JSON은 읽기만 한다. Core 쪽은 같은 C# 테스트가
    DL_IMP082_TEST_EXPORT 폴더를 읽어 Excel 정의·실행 사건열과 대조한다 (환경 변수가 없으면 C# 문서 작성기로 같은 검증)."""

    def test_official_exporter_output_runs_composite_core_roundtrip(self):
        staging = REPO / "DarkLegion" / "CatalogStaging"
        files = sorted(staging.glob("*.xlsx"))
        self.assertEqual(len(files), 17, "공식 staging 파일 수")
        tables = {}
        for file in files:
            source = openpyxl.load_workbook(file, read_only=True, data_only=True)
            try:
                for sheet in source.worksheets:
                    header, rows = _sheet_rows(sheet)
                    table = tables.setdefault(sheet.title, {"header": [], "rows": []})
                    table["header"] += [key for key in header if key is not None and key not in table["header"]]
                    table["rows"] += [{k: v for k, v in zip(header, row) if k is not None and v is not None} for row in rows]
            finally:
                source.close()
        self.assertEqual(sum(len(t["rows"]) for t in tables.values()), 672, "공식 staging 행 수 (IMP-109: 664 + 8)")
        with tempfile.TemporaryDirectory() as temporary:
            root = pathlib.Path(temporary)
            book = openpyxl.Workbook()
            book.remove(book.active)
            for name, table in tables.items():
                sheet = book.create_sheet(name)
                sheet.append(table["header"])
                for row in table["rows"]:
                    sheet.append([row.get(key) for key in table["header"]])
            book.save(root / "staging.xlsx")
            exported = subprocess.run(
                [sys.executable, str(EXPORTER), "--catalog", "--input", str(root / "staging.xlsx"), "--out", str(root / "json")],
                capture_output=True, text=True, encoding="utf-8", timeout=180, env=ENV,
            )
            self.assertEqual(exported.returncode, 0, exported.stderr)
            self.assertEqual(len(list((root / "json").glob("*.json"))), 16)
            core = subprocess.run(
                ["dotnet", "test", str(REPO / "tools" / "dotnet" / "DarkLegion.Core.Tests"), "--nologo",
                 "--filter", "FullyQualifiedName~Imp082CompositeCoreRuntimeTests.ExcelToJsonToCore_RoundTrip_SameDefinitions",
                 "--logger", "console;verbosity=normal"],
                capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=600,
                env=dict(ENV, DL_IMP082_TEST_EXPORT=str(root / "json")),
            )
            self.assertEqual(core.returncode, 0, core.stdout[-4000:] + core.stderr[-2000:])
            self.assertIn("ExcelToJsonToCore_RoundTrip_SameDefinitions", core.stdout, "왕복 테스트가 실제로 실행됨")


if __name__ == "__main__":
    unittest.main()
