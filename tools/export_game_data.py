#!/usr/bin/env python3
"""정본 Excel을 Unity 임포터용 JSON으로 내보낸다 (`01` D-40, `38` §2·§3, 이슈 #35).

사용법 (저장소 루트에서):
    python3 tools/export_game_data.py                 # DarkLegion/DesignData/에 JSON을 쓴다
    python3 tools/export_game_data.py --check         # 쓰지 않고, Excel과 다른 JSON만 출력 (exit 1)
    python3 tools/export_game_data.py --out DIR       # 다른 폴더에 쓴다 (테스트용)

원칙
- 내보내는 시트와 이름은 SHEETS 표 하나에만 둔다. `38` §3 표와 같다.
- check_design.py가 0 failed가 아니면 내보내지 않는다 (--check는 예외: 비교만 한다).
- 생성된 JSON은 손으로 고치지 않는다. Excel을 고친 뒤 다시 내보낸다.
RD-18: python3 tools/export_game_data.py --catalog --input BOOK.xlsx --out DIR [--check]
공식 이름의 시트 16개를 사용하며 배열 셀은 JSON 배열 텍스트로 입력한다.
수식·오류 셀은 입력 워크북에서 값으로 확정한다.
RD-18 §17: python3 tools/export_game_data.py --text [--input BOOK.xlsx] [--out DIR] [--check]
공식 문구 표(DarkLegion/OfficialText.xlsx)를 DarkLegion/OfficialText/official_text_ko.json으로 변환한다.
표시 전용이라 위 공식 이름의 시트 16개와 카탈로그 폴더에 섞지 않는다.
의존성: openpyxl, 카탈로그 모드에는 .NET 8 SDK
"""
import argparse
import json
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

import openpyxl

import official_text

ROOT = pathlib.Path(__file__).resolve().parent.parent
DESIGN = ROOT / "docs" / "design"
DEFAULT_OUT = ROOT / "DarkLegion" / "DesignData"

F04, F06, F08 = "04_밸런스_테이블.xlsx", "06_콘텐츠_마스터.xlsx", "08_카드_데이터베이스.xlsx"
F09, F10, F12, F14 = "09_몬스터_바이블.xlsx", "10_적_바이블.xlsx", "12_상태이상_마스터.xlsx", "14_보스_패턴.xlsx"

# (JSON 이름, 원본 파일, 원본 시트) — `38` §3 표와 같은 순서
SHEETS = [
    ("Cards_Master", F08, "Cards_Master"),
    ("Cards_Effect", F08, "Cards_Effect"),
    ("Cards_Upgrade", F08, "Cards_Upgrade"),
    ("Cards_FloorUnlock", F08, "Cards_FloorUnlock"),
    ("Curse_Cards", F08, "Curse_Cards"),
    ("Cards_Text", F08, "Cards_Text"),
    ("Keywords", F08, "Keywords"),
    ("Monsters_Master", F09, "Monsters_Master"),
    ("Monster_Effects", F09, "Monster_Effects"),
    ("Fusion_Recipes", F09, "Fusion_Recipes"),
    ("Fusion_RandomPool", F09, "Fusion_RandomPool"),
    ("Enemies_Master", F10, "Enemies_Master"),
    ("Enemy_Actions", F10, "Enemy_Actions"),
    ("Boss_List", F14, "Boss_List"),
    ("Boss_TurnCycle", F14, "Boss_TurnCycle"),
    ("Boss_Phase", F14, "Boss_Phase"),
    ("Relics_MVP", F06, "Relics_MVP"),
    ("Events_MVP", F06, "Events_MVP"),
    ("Event_FloorPool", F06, "Event_FloorPool"),
    ("Encounters", F06, "Encounters"),
    ("Shop_Prices", F06, "Shop_Prices"),
    ("Consumables", F06, "Consumables"),
    ("Reward_BattleTable", F06, "Reward_BattleTable"),
    ("Reward_EliteRelic", F06, "Reward_EliteRelic"),
    ("RestNode_Rules", F06, "RestNode_Rules"),
    ("Meta_Currency", F06, "Meta_Currency"),
    ("Meta_Unlock", F06, "Meta_Unlock"),
    ("Meta_Achievement", F06, "Meta_Achievement"),
    ("Status_Master", F12, "Status_Master"),
    ("Player_Stats", F04, "Player_Stats"),
    ("Position_Bonus", F04, "Position_Bonus"),
    ("Floor_Scale", F04, "Floor_Scale"),
]

PERCENT = re.compile(r"^(-?\d+(?:\.\d+)?)%$")
LEVEL = re.compile(r"^Lv(\d+)$")
EMPTY_MARKS = {"", "—", "-"}


def convert(v):
    """`38` §2 규칙: 백분율 → 소수, Y/N → bool, Lv1 → 1, 빈 칸·대시 → null."""
    if isinstance(v, str):
        s = v.strip()
        if s in EMPTY_MARKS:
            return None
        if s == "Y":
            return True
        if s == "N":
            return False
        m = PERCENT.match(s)
        if m:
            return round(float(m.group(1)) / 100, 6)
        m = LEVEL.match(s)
        if m:
            return int(m.group(1))
        return s
    if isinstance(v, float) and v.is_integer():
        return int(v)
    return v


def rows_of(ws):
    it = ws.iter_rows(values_only=True)
    header = [h for h in next(it)]
    width = max(i + 1 for i, h in enumerate(header) if h is not None)
    header = header[:width]
    out = []
    for raw in it:
        raw = list(raw[:width]) + [None] * (width - len(raw[:width]))
        if raw[0] is None or (isinstance(raw[0], str) and not raw[0].strip()):
            break  # 첫 열(ID)이 비면 끝 (`38` §2)
        out.append({str(h): convert(v) for h, v in zip(header, raw) if h is not None})
    return out


def render(design):
    """{파일 이름: JSON 문자열}"""
    books = {}
    out = {}
    for name, f, s in SHEETS:
        if f not in books:
            books[f] = openpyxl.load_workbook(design / f, data_only=True, read_only=True)
        doc = {"source": f"{f}/{s}", "rows": rows_of(books[f][s])}
        out[f"{name}.json"] = json.dumps(doc, ensure_ascii=False, indent=2) + "\n"
    return out


def run(design, out_dir, write):
    """Excel과 다른 JSON 파일 이름 목록. write=True면 다른 파일을 다시 쓴다."""
    want = render(pathlib.Path(design))
    out_dir = pathlib.Path(out_dir)
    stale = [n for n, text in want.items()
             if not (out_dir / n).exists() or (out_dir / n).read_text(encoding="utf-8") != text]
    extra = sorted(p.name for p in out_dir.glob("*.json") if p.name not in want) if out_dir.exists() else []
    if write and stale:
        out_dir.mkdir(parents=True, exist_ok=True)
        for n in stale:
            (out_dir / n).write_text(want[n], encoding="utf-8")
    return stale, extra


def design_ok():
    r = subprocess.run([sys.executable, str(ROOT / "tools" / "check_design.py")], capture_output=True, text=True, cwd=ROOT)
    return r.returncode == 0, r.stdout.strip().splitlines()[-1:] if r.stdout else []


CATALOG_TABLES = (
    "ClassDef", "CardDef", "AllyMonsterDef", "EnemyDef", "BossPatternDef",
    "EncounterDef", "StatusDef", "FloorEffectDef", "RelicDef", "EffectDef",
    "FusionRecipeDef", "EvolutionPathDef", "PoolDef", "EventDef",
    "MapSlotTemplate", "NodeBuffDef",
)
ARRAY_FIELDS = {
    "EncounterDef": {"enemyIds", "queueEnemyIds"},
    "EffectDef": {"branches"},
    "PoolDef": {"entries"},
    # FIX-10E: CardDef.effectIds는 공식 JSON 배열로 보존한다 (단일 effectId와 배타, 순서 유지).
    "CardDef": {"effectIds"},
    # IMP-040A: 복수 특성 아군 몬스터의 effectIds도 순서 보존 JSON 배열이다 (RD-18 §6.3).
    "AllyMonsterDef": {"effectIds"},
    # IMP-043A A-05: RelicDef.eligibleFloors는 층별 획득 자격 정수 배열 단일 소유 필드 (RD-18 §16.3).
    "RelicDef": {"eligibleFloors"},
    # IMP-040C D-1: EvolutionPathDef.outcomes는 결과 순서(Core RNG 구간)를 보존하는 JSON 객체 배열이다 (RD-18 §5·§6.7).
    "EvolutionPathDef": {"outcomes"},
    # IMP-041B D-1: BossPatternDef.steps는 1~10단계 순서를 보존하는 JSON 객체 배열이다 (RD-18 §6.13).
    "BossPatternDef": {"steps"},
    # IMP-043B D-02: EventDef.eligibleFloors는 적격 층 정수 배열, choices는 선택지 ①~③ 선언 구조 JSON 객체 배열이다 (RD-18 §6.16).
    "EventDef": {"eligibleFloors", "choices"},
}
EFFECT_IDS_TABLES = {"CardDef", "AllyMonsterDef"}
VALIDATOR = ROOT / "tools" / "dotnet" / "DarkLegion.CatalogCheck"


def unique_json_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"중복 JSON 키: {key}")
        result[key] = value
    return result


def catalog_rows(sheet, label):
    rows = sheet.iter_rows()
    header = [cell.value for cell in next(rows, ())]
    while header and header[-1] is None:
        header.pop()
    if not header or any(not isinstance(key, str) or not key.strip() for key in header):
        raise ValueError(f"{label}:1 필드 이름이 비어 있거나 문자열이 아닙니다")
    header = [key.strip() for key in header]
    if len(set(header)) != len(header):
        raise ValueError(f"{label}:1 중복 필드 이름")
    expected = {"id", "displayName", "kind"}
    if expected - set(header):
        raise ValueError(f"{label}:1 필수 필드 누락: {', '.join(sorted(expected - set(header)))}")

    result = []
    positions = {}
    for number, raw in enumerate(rows, 2):
        for index, cell in enumerate(raw):
            if cell.data_type in {"e", "f"}:
                key = header[index] if index < len(header) else index + 1
                raise ValueError(f"{label}:{number} {key}: Excel 수식 또는 오류 셀은 값으로 확정해야 합니다")
        cells = [cell.value for cell in raw]
        if all(v is None or isinstance(v, str) and not v.strip() for v in cells):
            continue
        if any(v is not None for v in cells[len(header):]):
            raise ValueError(f"{label}:{number} 필드 이름 없는 열에 값이 있습니다")
        row = {}
        for key, value in zip(header, cells):
            if isinstance(value, str):
                value = value.strip()
                if not value:
                    continue
                if key in ARRAY_FIELDS.get(sheet.title, ()):
                    try:
                        value = json.loads(value, object_pairs_hook=unique_json_object)
                    except ValueError as error:
                        raise ValueError(f"{label}:{number} {key}: JSON 배열을 읽을 수 없습니다") from error
                    if not isinstance(value, list):
                        raise ValueError(f"{label}:{number} {key}: JSON 배열이어야 합니다")
                    if key == "steps" and any(not isinstance(item, dict) for item in value):
                        raise ValueError(f"{label}:{number} steps: JSON 객체 배열이어야 합니다")
                    if key == "choices" and any(not isinstance(item, dict) for item in value):
                        raise ValueError(f"{label}:{number} choices: JSON 객체 배열이어야 합니다")
                elif key == "branches":
                    raise ValueError(f"{label}:{number} branches: EffectDef 전용 필드입니다")
                elif key == "steps":
                    raise ValueError(f"{label}:{number} steps: BossPatternDef 전용 필드입니다")
                elif key == "effectIds" and sheet.title not in EFFECT_IDS_TABLES:
                    raise ValueError(
                        f"{label}:{number} effectIds: CardDef 전용 필드입니다 (복수 특성 AllyMonsterDef 예외, RD-18 / FIX-10E·§6.3)"
                    )
            elif value is None:
                continue
            else:
                if key == "branches":
                    raise ValueError(f"{label}:{number} branches: JSON 배열 문자열이어야 합니다")
                if key == "steps":
                    raise ValueError(f"{label}:{number} steps: JSON 배열 문자열이어야 합니다")
                value = convert(value)
                if key == "effectIds" and sheet.title not in EFFECT_IDS_TABLES:
                    raise ValueError(
                        f"{label}:{number} effectIds: CardDef 전용 필드입니다 (복수 특성 AllyMonsterDef 예외, RD-18 / FIX-10E·§6.3)"
                    )
            try:
                json.dumps(value, allow_nan=False)
            except (TypeError, ValueError) as error:
                raise ValueError(f"{label}:{number} {key}: JSON으로 변환할 수 없는 값") from error
            row[key] = value
        index = len(result)
        identifier = row.get("id")
        positions.setdefault(f"row[{index}]", []).append(number)
        if isinstance(identifier, str):
            positions.setdefault(identifier, []).append(number)
        result.append(row)
    return result, positions


def render_catalog(workbook):
    if not workbook.is_file():
        raise ValueError(f"입력 Excel 파일 누락: {workbook}")
    book = openpyxl.load_workbook(workbook, data_only=False, read_only=True)
    documents = {}
    locations = {}
    try:
        missing = [name for name in CATALOG_TABLES if name not in book.sheetnames]
        if missing:
            raise ValueError(f"{workbook}: 필수 시트 누락: {', '.join(missing)}")
        for name in CATALOG_TABLES:
            label = f"{workbook.name}/{name}"
            rows, locations[name] = catalog_rows(book[name], label)
            documents[name] = json.dumps({"source": label, "rows": rows}, ensure_ascii=False,
                                         sort_keys=True, indent=2, allow_nan=False) + "\n"
    finally:
        book.close()
    validate_catalog(documents, locations, workbook)
    return {f"{name}.json": text.encode("utf-8") for name, text in documents.items()}


def validate_catalog(documents, locations, workbook):
    result = subprocess.run(
        ["dotnet", "run", "--project", str(VALIDATOR), "--verbosity", "quiet"],
        input=json.dumps(documents, ensure_ascii=True), capture_output=True,
        encoding="utf-8", timeout=120,
    )
    try:
        errors = json.loads(result.stdout)
        if not isinstance(errors, list):
            raise ValueError("검증 결과가 배열이 아닙니다")
    except ValueError as error:
        raise ValueError(f"IMP-036 검증기 실행 실패: {result.stderr.strip() or result.stdout.strip()}") from error
    if errors:
        messages = []
        for error in errors:
            table, identifier = error["Table"], error["RecordId"]
            positions = locations.get(table, {}).get(identifier, [])
            rows = f":{','.join(map(str, positions))}" if positions else ""
            messages.append(f"{workbook.name}/{table}{rows} [{error['Kind']}] "
                            f"{identifier}.{error['Field']} ({error['ActualOrTargetValue']}): {error['Reason']}")
        raise ValueError("\n".join(messages))
    if result.returncode:
        raise ValueError(f"IMP-036 검증기 비정상 종료: {result.returncode}")


def linked(path):
    return path.is_symlink() or path.is_junction()


def catalog_entries(output, documents):
    """출력 디렉터리에는 공식 JSON 이름의 일반 파일만 허용한다 (--check·게시 공통)."""
    entries = {path.name: path for path in output.iterdir()} if output.exists() else {}
    foreign = sorted(name for name, path in entries.items()
                     if name not in documents or linked(path) or not path.is_file())
    if foreign:
        raise ValueError(f"{output}: 카탈로그 전용 파일 이외의 항목이 있습니다: {', '.join(foreign)}")
    return entries


def publish_catalog(output, documents):
    """검증된 카탈로그를 준비하고 기존 디렉터리를 복구 가능하게 교체한다."""
    output.parent.mkdir(parents=True, exist_ok=True)
    lock = output.with_name(f".{output.name}.catalog-lock")
    lock.mkdir()
    staging = None
    preserve_backup = False
    try:
        if linked(output):
            raise ValueError(f"출력 경로가 연결 경로입니다: {output}")
        catalog_entries(output, documents)
        staging = pathlib.Path(tempfile.mkdtemp(prefix=".catalog-", dir=output.parent))
        incoming = staging / "new"
        incoming.mkdir()
        for name, payload in documents.items():
            (incoming / name).write_bytes(payload)
        backup = staging / "previous"
        if output.exists():
            output.rename(backup)
        try:
            incoming.rename(output)
        except OSError:
            if backup.exists():
                try:
                    backup.rename(output)
                except OSError as error:
                    preserve_backup = True
                    shutil.rmtree(incoming, ignore_errors=True)
                    raise OSError(f"이전 정상 카탈로그를 복원할 수 없습니다. 보존 위치: {backup}") from error
            raise
    finally:
        try:
            if staging is not None and not preserve_backup:
                shutil.rmtree(staging)
        finally:
            lock.rmdir()


def catalog_main(args):
    parser = argparse.ArgumentParser(description="RD-18 논리 시트 16개를 분리된 JSON 카탈로그로 변환합니다.")
    parser.add_argument("--catalog", action="store_true", help="RD-18 카탈로그 모드")
    parser.add_argument("--input", type=pathlib.Path, required=True, help="공식 이름의 시트를 담은 .xlsx")
    parser.add_argument("--out", type=pathlib.Path, required=True, help="카탈로그 전용 출력 디렉터리")
    parser.add_argument("--check", action="store_true", help="검증 및 바이트 비교만 수행")
    options = parser.parse_args(args)
    output = options.out.resolve()
    workbook = options.input.resolve()
    try:
        for protected in (DEFAULT_OUT.resolve(), DESIGN.resolve(), workbook):
            if output == protected or output in protected.parents or protected in output.parents:
                raise ValueError("카탈로그 출력은 입력 Excel 및 레거시 경로와 분리해야 합니다")
        if linked(options.out):
            raise ValueError("출력 경로에 심볼릭 링크나 정션을 사용할 수 없습니다")
        documents = render_catalog(workbook)
        entries = catalog_entries(output, documents)
        stale = [name for name, payload in documents.items()
                 if name not in entries or entries[name].read_bytes() != payload]
        if options.check:
            for name in stale:
                print(f"[STALE] {name}")
            return int(bool(stale))
        if stale:
            publish_catalog(output, documents)
        print(f"{len(documents)} catalog file(s) validated → {output}")
        return 0
    except (OSError, ValueError, openpyxl.utils.exceptions.InvalidFileException,
            zipfile.BadZipFile, subprocess.TimeoutExpired) as error:
        print(error, file=sys.stderr)
        return 1



def text_main(args):
    """공식 문구 표 변환. 카탈로그·레거시 출력과 폴더를 나눈다."""
    parser = argparse.ArgumentParser(description="공식 문구 Excel을 표시 전용 JSON으로 변환합니다.")
    parser.add_argument("--text", action="store_true", help="공식 문구 모드")
    parser.add_argument("--input", type=pathlib.Path, default=official_text.WORKBOOK, help="시트 Text_ko를 담은 .xlsx")
    parser.add_argument("--out", type=pathlib.Path, default=official_text.OUTPUT, help="문구 JSON 출력 디렉터리")
    parser.add_argument("--check", action="store_true", help="변환 결과와 바이트 비교만 수행")
    options = parser.parse_args(args)
    output = options.out.resolve()
    try:
        for protected in (DEFAULT_OUT.resolve(), DESIGN.resolve(), official_text.CATALOG.resolve()):
            if output == protected or protected in output.parents or output in protected.parents:
                raise ValueError("문구 출력은 공식 카탈로그 및 레거시 경로와 분리해야 합니다")
        if linked(options.out):
            raise ValueError("출력 경로에 심볼릭 링크나 정션을 사용할 수 없습니다")
        payload = official_text.convert(options.input.resolve())
        target = output / official_text.FILE_NAME
        stale = not target.is_file() or target.read_bytes() != payload
        if options.check:
            if stale:
                print(f"[STALE] {official_text.FILE_NAME}")
            return int(stale)
        if stale:
            output.mkdir(parents=True, exist_ok=True)
            # 쓰다가 멈춰도 기존 파일이 깨지지 않게 임시 파일로 바꿔치기한다.
            staging = target.with_suffix(".tmp")
            staging.write_bytes(payload)
            staging.replace(target)
        print(f"{official_text.FILE_NAME} validated → {output}")
        return 0
    except (OSError, ValueError, openpyxl.utils.exceptions.InvalidFileException, zipfile.BadZipFile) as error:
        print(error, file=sys.stderr)
        return 1


def main():
    args = sys.argv[1:]
    if "--text" in args:
        sys.exit(text_main(args))
    if "--catalog" in args:
        sys.exit(catalog_main(args))
    if any(arg == "--input" or arg.startswith("--input=") for arg in args):
        sys.exit("--input은 --catalog·--text 모드에서만 사용할 수 있습니다")
    check_only = "--check" in args
    out_dir = pathlib.Path(args[args.index("--out") + 1]) if "--out" in args else DEFAULT_OUT
    if not check_only:
        ok, last = design_ok()
        if not ok:
            print("check_design.py가 실패해서 내보내지 않는다:", *last)
            sys.exit(1)
    stale, extra = run(DESIGN, out_dir, write=not check_only)
    for n in stale:
        print(("[STALE] " if check_only else "[WROTE] ") + n)
    for n in extra:
        print(f"[EXTRA] {n} (SHEETS 표에 없는 JSON)")
    print(f"{len(stale)} file(s) {'differ from Excel' if check_only else 'written'} → {out_dir}")
    sys.exit(1 if check_only and (stale or extra) else 0)


if __name__ == "__main__":
    main()
