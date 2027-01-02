#!/usr/bin/env python3
"""TP-29 A: IMP-109가 공식 데이터에서 승인한 것만 바꿨는지 기준 커밋과 견준다 (BAC-01·04·33).

    python tools/check_imp109_baseline.py

결과와 종료 코드:
  PASS (0)     승인 목록의 필드와 새 행 8개만 바뀌었다
  FAIL (1)     목록에 없는 변경이 있거나, 승인한 변경이 빠졌거나 값이 다르다
  NOT RUN (2)  기준 커밋을 읽지 못해 견주지 못했다. 통과가 아니다. 다른 커밋으로 대신하지 않는다

IMP-109의 완료 증거를 만드는 검사라서 시험 묶음(test_*.py)에 넣지 않는다.
IMP-064 EXEC-03에서 승인한 3층 HP(N32 18, N33 13, L3 22)와 BAL-02 카드 값
(NEC_SK08·ELE_SK05·HOL_SK03 비용 1, EXEC-04 정정 BEA_SK01 피해 5), EXEC-04 4층 HP
(N41 18, N42 17, N43 21, L4 27, B4 42) 및 BAL-06(BEA_TR01 피해 11)은 이 목록의 현재 승인값으로 반영한다.
그 뒤에도 데이터를 지키는 검사(TP-29 B)는 Git 이력 없이 도는 Core 시험의 콘텐츠 지문이다.
"""
from __future__ import annotations

import json
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
FOLDER = "DarkLegion/OfficialCatalog"
BASELINE = "bdd9c084801ab963baef317130572d6a1244f48a"
ABSENT = "(없음)"

# 승인 목록: {표: {ID: {필드: (기준 값, 승인 값)}}}. D-112의 56필드와 D-113·D-114의 startRelicId 4필드.
APPROVED = {
    "EnemyDef": {
        "RD16-N21": {"hp": (10, 14), "atk": (2, 4)},
        "RD16-N22": {"hp": (12, 16), "atk": (3, 7)},
        "RD16-N23": {"hp": (14, 19), "atk": (4, 8)},
        "RD16-L2": {"hp": (18, 27), "atk": (3, 4)},
        "RD16-B2": {"hp": (32, 35), "atk": (3, 8)},
        "RD16-N31": {"hp": (14, 17), "atk": (3, 4)},
        "RD16-N32": {"hp": (16, 18), "atk": (3, 7)},
        "RD16-N33": {"hp": (12, 13), "atk": (4, 8)},
        "RD16-L3": {"hp": (20, 22), "atk": (4, 7)},
        "RD16-B3": {"hp": (36, 40), "atk": (4, 9)},
        "RD16-N41": {"hp": (16, 18), "atk": (4, 8)},
        "RD16-N42": {"hp": (14, 17), "atk": (3, 4)},
        "RD16-N43": {"hp": (18, 21), "atk": (5, 10)},
        "RD16-L4": {"hp": (24, 27), "atk": (4, 9)},
        "RD16-B4": {"atk": (4, 10)},
        "RD16-N51": {"hp": (18, 23), "atk": (4, 7)},
        "RD16-N52": {"hp": (16, 20), "atk": (5, 8)},
        "RD16-N53": {"hp": (22, 27)},
        "RD16-L5": {"hp": (26, 32), "atk": (3, 4)},
        "RD16-B5": {"hp": (50, 55), "atk": (5, 10)},
    },
    "EncounterDef": {
        "ENC.F3.B1": {"enemyIds": (["RD16-B3", "RD16-N31"], ["RD16-B3", "RD16-N31", "RD16-N33"])},
        "ENC.F4.B1": {"enemyIds": (["RD16-B4", "RD16-N42"], ["RD16-B4", "RD16-N42", "RD16-N43"])},
        "ENC.F5.B1": {"enemyIds": (["RD16-B5", "RD16-N51"], ["RD16-B5", "RD16-N51", "RD16-N52"])},
    },
    "AllyMonsterDef": {
        "RD15_M_HOL_NM01": {"atk": (4, 3)},
        "RD15_M_HOL_NM02": {"atk": (3, 2)},
        "RD15_M_HOL_NM14": {"hp": (10, 9)},
        "RD15_M_HOL_TP03": {"atk": (6, 4), "def": (1, 0)},
        "RD15_M_NEC_TP01": {"atk": (5, 4)},
        "RD15_M_NEC_TP02": {"hp": (14, 16)},
        "RD15_M_NEC_TP03": {"hp": (14, 17)},
        "RD15_M_ELE_TP03": {"hp": (14, 17), "atk": (4, 5)},
        "RD15_M_BEA_TP03": {"hp": (14, 16)},
    },
    "EffectDef": {
        "EFF.MON.HOL.TP03.A": {"amount": (5, 3)},
        "EFF.MON.NEC.TP01.A": {"amount": (2, 1)},
        "EFF.NEC.BLOOD_MARK": {"branches.0.steps.0.followUp.amount": (5, 2)},
        "EFF.BEA.SK01": {"amount": (4, 5)},
        "EFF.BEA.TR01": {"amount": (9, 11)},
    },
    "CardDef": {
        "RD15_C_NEC_SK08": {"cost": (2, 1)},
        "RD15_C_ELE_SK05": {"cost": (2, 1)},
        "RD15_C_HOL_SK03": {"cost": (2, 1)},
    },
    "ClassDef": {
        "CLASS.NEC": {"startRelicId": (ABSENT, "RD17-S01")},
        "CLASS.ELE": {"startRelicId": (ABSENT, "RD17-S02")},
        "CLASS.BEA": {"startRelicId": (ABSENT, "RD17-S03")},
        "CLASS.HOL": {"startRelicId": (ABSENT, "RD17-S04")},
    },
}
# 새 행 8개 (D-114). 내용은 두 검사기가 고정값으로 본다.
NEW_ROWS = {
    "RelicDef": ["RD17-S01", "RD17-S02", "RD17-S03", "RD17-S04"],
    "EffectDef": ["EFF.RELIC.S01", "EFF.RELIC.S02", "EFF.RELIC.S03", "EFF.RELIC.S04"],
}


class BaselineMissing(Exception):
    """기준 커밋을 읽을 수 없다. 비교가 실패한 것이 아니라 비교하지 못한 것이다."""


def git(*args: str) -> str:
    try:
        done = subprocess.run(["git", "-C", str(ROOT), *args], capture_output=True, text=True, encoding="utf-8")
    except OSError as error:
        raise BaselineMissing(f"git을 실행할 수 없습니다 ({error})") from error
    if done.returncode != 0:
        raise BaselineMissing((done.stderr.strip().splitlines() or ["git 오류"])[-1])
    return done.stdout


def read_baseline() -> dict[str, str]:
    git("cat-file", "-e", BASELINE + "^{commit}")
    names = [n for n in git("ls-tree", "--name-only", BASELINE, FOLDER + "/").splitlines() if n.endswith(".json")]
    return {pathlib.PurePosixPath(n).stem: git("show", f"{BASELINE}:{n}") for n in names}


def read_current() -> dict[str, str]:
    return {p.stem: p.read_text(encoding="utf-8") for p in sorted((ROOT / FOLDER).glob("*.json"))}


def differences(before, after, path=""):
    """다른 곳마다 (경로, 기준 값, 지금 값). 길이가 다른 배열은 통째로 하나다."""
    if isinstance(before, dict) and isinstance(after, dict):
        for key in sorted(before.keys() | after.keys()):
            yield from differences(before.get(key, ABSENT), after.get(key, ABSENT), f"{path}.{key}" if path else key)
    elif isinstance(before, list) and isinstance(after, list) and len(before) == len(after):
        for i, pair in enumerate(zip(before, after)):
            yield from differences(*pair, f"{path}.{i}")
    elif type(before) is not type(after) or before != after:
        yield path, before, after


def problems(base: dict[str, str], current: dict[str, str]) -> list[str]:
    """승인 목록과 실제 변경의 차이. 비어 있으면 정확히 승인한 것만 바뀌었다. 인자는 {표: JSON 파일 내용}이다."""
    out = [f"{table}: 표가 한쪽에만 있습니다" for table in sorted(base.keys() ^ current.keys())]
    for table in sorted(base.keys() & current.keys()):
        if table not in APPROVED and table not in NEW_ROWS and base[table] != current[table]:
            out.append(f"{table}: 바꾸지 않기로 한 파일의 내용이 다릅니다")
        old, new = ({row["id"]: row for row in json.loads(text)["rows"]} for text in (base[table], current[table]))
        added, approved_rows = [i for i in new if i not in old], NEW_ROWS.get(table, [])
        out += [f"{table}/{i}: 승인하지 않은 새 행" for i in added if i not in approved_rows]
        out += [f"{table}/{i}: 승인한 새 행이 없습니다" for i in approved_rows if i not in added]
        out += [f"{table}/{i}: 기준에 있던 행이 없습니다" for i in old if i not in new]
        if [i for i in new if i in old] != [i for i in old if i in new]:
            out.append(f"{table}: 행 순서가 바뀌었습니다")
        for row_id in (i for i in old if i in new):
            found = {path: (a, b) for path, a, b in differences(old[row_id], new[row_id])}
            approved = APPROVED.get(table, {}).get(row_id, {})
            for path in sorted(found.keys() | approved.keys()):
                if found.get(path) != approved.get(path):
                    out.append(f"{table}/{row_id}/{path}: 승인 {approved.get(path, '없음')}, 실제 {found.get(path, '바뀌지 않음')}")
    return out


def main() -> int:
    try:
        base = read_baseline()
    except BaselineMissing as reason:
        print("TP-29 A 기준선 대조: NOT RUN (견주지 못했습니다. 통과가 아닙니다)")
        print(f"  까닭: 기준 커밋 {BASELINE}을 읽을 수 없습니다. {reason}")
        print(f"  얕은 복제라면: git fetch --depth 1 origin {BASELINE}")
        return 2
    found = problems(base, read_current())
    print(f"TP-29 A 기준선 대조: {'FAIL' if found else 'PASS'}")
    print(f"  기준 커밋 {BASELINE}, 공식 JSON {len(base)}종 {sum(len(json.loads(t)['rows']) for t in base.values())}행")
    if found:
        print(f"  승인 목록과 다른 곳 {len(found)}건")
        print("\n".join("    " + line for line in found))
        return 1
    fields = sum(len(f) for rows in APPROVED.values() for f in rows.values())
    print(f"  승인한 변경 {fields}필드와 새 행 {sum(map(len, NEW_ROWS.values()))}개가 모두 값까지 같고, 그 밖의 차이는 없습니다")
    return 0


if __name__ == "__main__":
    sys.exit(main())
