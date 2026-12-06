#!/usr/bin/env python3
"""공식 Excel ↔ JSON 16종 일치 검증 (IMP-037C FIX-02).

IMP-037A exporter를 재사용한다. 원본을 수정하지 않는다.

  python tools/official_catalog_excel_check.py --input BOOK.xlsx --out DIR

환경변수:
  DARKLEGION_OFFICIAL_CATALOG_XLSX  공식 Excel
  DARKLEGION_OFFICIAL_CATALOG       공식 JSON 디렉터리
"""
from __future__ import annotations

import argparse
import hashlib
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
EXPORTER = ROOT / "tools" / "export_game_data.py"


def file_sha256(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def snapshot_files(directory: pathlib.Path) -> dict[str, str]:
    if not directory.is_dir():
        return {}
    out = {}
    for path in sorted(directory.glob("*.json")):
        if path.is_symlink() or path.is_junction():
            continue
        if path.is_file():
            out[path.name] = file_sha256(path)
    return out


def verify(workbook: pathlib.Path, output: pathlib.Path) -> int:
    if not workbook.is_file():
        print(f"공식 Excel 원본이 없거나 파일이 아닙니다: {workbook}", file=sys.stderr)
        return 1
    try:
        before_book = file_sha256(workbook)
    except OSError as error:
        print(f"공식 Excel 접근 실패: {workbook}: {error}", file=sys.stderr)
        return 1

    before_json = snapshot_files(output)
    cmd = [
        sys.executable,
        str(EXPORTER),
        "--catalog",
        "--input",
        str(workbook),
        "--out",
        str(output),
        "--check",
    ]
    try:
        result = subprocess.run(
            cmd,
            cwd=str(ROOT),
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=180,
        )
    except subprocess.TimeoutExpired:
        print("공식 Excel/JSON 일치 검증 타임아웃", file=sys.stderr)
        return 1
    except OSError as error:
        print(f"공식 Excel/JSON 일치 검증 도구 실행 실패: {error}", file=sys.stderr)
        return 1

    try:
        after_book = file_sha256(workbook)
    except OSError as error:
        print(f"검증 후 Excel 접근 실패: {error}", file=sys.stderr)
        return 1
    after_json = snapshot_files(output)
    if before_book != after_book or before_json != after_json:
        print("검증 과정에서 원본 Excel/JSON이 변경되었습니다 (자동 수정 금지).", file=sys.stderr)
        return 1

    if result.returncode != 0:
        sys.stdout.write(result.stdout or "")
        sys.stderr.write(result.stderr or "")
        print(f"공식 Excel/JSON 불일치 또는 검증 실패 (exit={result.returncode})", file=sys.stderr)
        return 1

    print(f"official Excel/JSON match OK → {output}")
    return 0


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="공식 Excel과 JSON 16종 일치 검증")
    parser.add_argument("--input", type=pathlib.Path, help="공식 카탈로그 Excel")
    parser.add_argument("--out", type=pathlib.Path, help="공식 JSON 디렉터리")
    args = parser.parse_args(argv)
    workbook = args.input
    output = args.out
    if workbook is None:
        import os
        env = os.environ.get("DARKLEGION_OFFICIAL_CATALOG_XLSX")
        workbook = pathlib.Path(env) if env else None
    if output is None:
        import os
        env = os.environ.get("DARKLEGION_OFFICIAL_CATALOG")
        output = pathlib.Path(env) if env else None
    if workbook is None or output is None:
        print("--input/--out 또는 DARKLEGION_OFFICIAL_CATALOG_XLSX / DARKLEGION_OFFICIAL_CATALOG 필요", file=sys.stderr)
        return 2
    return verify(workbook.resolve(), output.resolve())


if __name__ == "__main__":
    sys.exit(main())
