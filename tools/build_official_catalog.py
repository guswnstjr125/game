#!/usr/bin/env python3
"""공식 staging Excel 17개를 단일 정본 OfficialCatalog.xlsx와 JSON 16종으로 통합한다 (IMP-044, RD-18).

기존 파이프라인(check_catalog_staging.py + export_game_data.py --catalog)을 그대로 재사용한다.
원본 staging .xlsx 파일은 절대 수정하지 않는다.

사용법 (저장소 루트에서):
    python tools/build_official_catalog.py
    python tools/build_official_catalog.py --check
    python tools/build_official_catalog.py --staging DIR --xlsx OUT.xlsx --out JSON_DIR [--check]
"""
from __future__ import annotations

import argparse
import datetime
import pathlib
import subprocess
import sys

import openpyxl

ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS_DIR = ROOT / "tools"
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_catalog_staging  # noqa: E402
import export_game_data  # noqa: E402

DEFAULT_STAGING = ROOT / "DarkLegion" / "CatalogStaging"
DEFAULT_XLSX = ROOT / "DarkLegion" / "OfficialCatalog.xlsx"
DEFAULT_JSON_DIR = ROOT / "DarkLegion" / "OfficialCatalog"
CATALOG_TABLES = export_game_data.CATALOG_TABLES
FIXED_TIMESTAMP = datetime.datetime(2026, 1, 1, 0, 0, 0)


def collect_staging_tables(staging_dir: pathlib.Path) -> tuple[dict[str, list[str]], dict[str, list[dict]], dict]:
    """17개 staging 워크북을 검증한 뒤 논리 테이블 16개로 병합하고 ID 서수 정렬한다."""
    if not staging_dir.is_dir():
        raise ValueError(f"staging 디렉터리가 없습니다: {staging_dir}")
    paths = sorted(staging_dir.glob("*.xlsx"), key=lambda p: p.name)
    if not paths:
        raise ValueError(f"staging .xlsx 파일이 없습니다: {staging_dir}")

    report = check_catalog_staging.validate_workbooks(paths)
    if report["errors"]:
        preview = "\n".join(report["errors"][:20])
        raise ValueError(f"staging 검증 오류 {len(report['errors'])}건:\n{preview}")
    pending_count = len(report["pending_external_references"])
    if pending_count != 0:
        raise ValueError(f"staging 미해결 외부 참조(PendingExternal) {pending_count}건: 0건이어야 합니다.")

    headers_by_table: dict[str, list[str]] = {t: [] for t in CATALOG_TABLES}
    rows_by_table: dict[str, list[dict]] = {t: [] for t in CATALOG_TABLES}
    seen_ids: dict[str, dict[str, str]] = {t: {} for t in CATALOG_TABLES}

    for path in paths:
        wb = openpyxl.load_workbook(path, data_only=False, read_only=True)
        try:
            for sheet_name in wb.sheetnames:
                if sheet_name not in rows_by_table:
                    raise ValueError(f"{path.name}: 공식 16종에 없는 시트 '{sheet_name}'")
                ws = wb[sheet_name]
                raw_rows = list(ws.iter_rows(values_only=True))
                if not raw_rows:
                    continue
                header = [str(c).strip() if c is not None else "" for c in raw_rows[0]]
                while header and header[-1] == "":
                    header.pop()
                if not header or "id" not in header:
                    raise ValueError(f"{path.name}/{sheet_name}: 헤더에 'id' 열이 없습니다.")
                if len(set(header)) != len(header):
                    raise ValueError(f"{path.name}/{sheet_name}: 중복 헤더 열이 있습니다.")

                table_headers = headers_by_table[sheet_name]
                if "id" not in table_headers:
                    table_headers.append("id")
                for col in header:
                    if col != "" and col not in table_headers:
                        table_headers.append(col)

                for row_idx, values in enumerate(raw_rows[1:], start=2):
                    if all(v is None or (isinstance(v, str) and v.strip() == "") for v in values):
                        continue
                    record = {}
                    for col_idx, col_name in enumerate(header):
                        if not col_name:
                            continue
                        val = values[col_idx] if col_idx < len(values) else None
                        if isinstance(val, str) and val.startswith("="):
                            raise ValueError(f"{path.name}/{sheet_name}:{row_idx}.{col_name}: 수식 셀은 허용되지 않습니다.")
                        record[col_name] = val
                    rec_id = record.get("id")
                    if not isinstance(rec_id, str) or rec_id.strip() == "":
                        raise ValueError(f"{path.name}/{sheet_name}:{row_idx}: 유효하지 않은 id={rec_id!r}")
                    rec_id = rec_id.strip()
                    record["id"] = rec_id
                    if rec_id in seen_ids[sheet_name]:
                        raise ValueError(
                            f"{sheet_name}: 중복 ID '{rec_id}' ({seen_ids[sheet_name][rec_id]} vs {path.name}:{row_idx})"
                        )
                    seen_ids[sheet_name][rec_id] = f"{path.name}:{row_idx}"
                    rows_by_table[sheet_name].append(record)
        finally:
            wb.close()

    for table in CATALOG_TABLES:
        if not headers_by_table[table]:
            raise ValueError(f"필수 논리 테이블 '{table}'의 행/헤더가 비어 있습니다.")
        rows_by_table[table].sort(key=lambda r: r["id"])

    return headers_by_table, rows_by_table, report


def _normalize_cell(v):
    if v is None:
        return None
    if isinstance(v, str) and v == "":
        return None
    return v


def read_workbook_logical(xlsx_path: pathlib.Path) -> tuple[list[str], dict[str, list[str]], dict[str, list[dict]]]:
    wb = openpyxl.load_workbook(xlsx_path, data_only=False, read_only=True)
    try:
        sheetnames = list(wb.sheetnames)
        headers: dict[str, list[str]] = {}
        rows: dict[str, list[dict]] = {}
        for name in sheetnames:
            raw = list(wb[name].iter_rows(values_only=True))
            if not raw:
                headers[name] = []
                rows[name] = []
                continue
            hdr = [str(c).strip() if c is not None else "" for c in raw[0]]
            while hdr and hdr[-1] == "":
                hdr.pop()
            headers[name] = hdr
            table_rows = []
            for vals in raw[1:]:
                if all(v is None or (isinstance(v, str) and v.strip() == "") for v in vals):
                    continue
                rec = {}
                for i, col in enumerate(hdr):
                    rec[col] = _normalize_cell(vals[i] if i < len(vals) else None)
                table_rows.append(rec)
            rows[name] = table_rows
        return sheetnames, headers, rows
    finally:
        wb.close()


def write_official_workbook(
    xlsx_path: pathlib.Path,
    headers_by_table: dict[str, list[str]],
    rows_by_table: dict[str, list[dict]],
) -> None:
    wb = openpyxl.Workbook()
    wb.remove(wb.active)
    wb.properties.creator = "DarkLegion Official Catalog Builder"
    wb.properties.lastModifiedBy = "DarkLegion Official Catalog Builder"
    wb.properties.created = FIXED_TIMESTAMP
    wb.properties.modified = FIXED_TIMESTAMP

    for table in CATALOG_TABLES:
        ws = wb.create_sheet(title=table)
        hdr = headers_by_table[table]
        ws.append(hdr)
        for rec in rows_by_table[table]:
            ws.append([_normalize_cell(rec.get(col)) for col in hdr])

    xlsx_path.parent.mkdir(parents=True, exist_ok=True)
    wb.save(xlsx_path)


def compare_workbook(
    xlsx_path: pathlib.Path,
    headers_by_table: dict[str, list[str]],
    rows_by_table: dict[str, list[dict]],
) -> list[str]:
    if not xlsx_path.is_file():
        return [f"공식 카탈로그 Excel이 없습니다: {xlsx_path}"]
    actual_sheets, actual_headers, actual_rows = read_workbook_logical(xlsx_path)
    diffs: list[str] = []
    if actual_sheets != list(CATALOG_TABLES):
        diffs.append(f"시트 목록 불일치: actual={actual_sheets} expected={list(CATALOG_TABLES)}")
        return diffs
    for table in CATALOG_TABLES:
        exp_hdr = headers_by_table[table]
        act_hdr = actual_headers.get(table, [])
        if act_hdr != exp_hdr:
            diffs.append(f"{table}: 헤더 불일치 actual={act_hdr} expected={exp_hdr}")
            continue
        exp_rows = [{col: _normalize_cell(r.get(col)) for col in exp_hdr} for r in rows_by_table[table]]
        act_rows = actual_rows.get(table, [])
        if len(act_rows) != len(exp_rows):
            diffs.append(f"{table}: 행 수 불일치 actual={len(act_rows)} expected={len(exp_rows)}")
            continue
        for idx, (ar, er) in enumerate(zip(act_rows, exp_rows)):
            if ar != er:
                diffs.append(f"{table}[{idx}] ({er.get('id')}): 셀 값 불일치")
                break
    return diffs


def run_export(xlsx_path: pathlib.Path, json_dir: pathlib.Path, check: bool) -> int:
    cmd = [
        sys.executable,
        str(ROOT / "tools" / "export_game_data.py"),
        "--catalog",
        "--input",
        str(xlsx_path),
        "--out",
        str(json_dir),
    ]
    if check:
        cmd.append("--check")
    result = subprocess.run(cmd, cwd=str(ROOT), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180)
    if result.stdout:
        sys.stdout.write(result.stdout)
    if result.stderr:
        sys.stderr.write(result.stderr)
    return result.returncode


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="공식 staging Excel 17개 → OfficialCatalog.xlsx 및 JSON 16종 통합")
    parser.add_argument("--staging", type=pathlib.Path, default=DEFAULT_STAGING, help="staging .xlsx 디렉터리")
    parser.add_argument("--xlsx", type=pathlib.Path, default=DEFAULT_XLSX, help="출력 OfficialCatalog.xlsx 경로")
    parser.add_argument("--out", type=pathlib.Path, default=DEFAULT_JSON_DIR, help="출력 공식 JSON 디렉터리")
    parser.add_argument("--check", action="store_true", help="쓰기 없이 staging ↔ OfficialCatalog.xlsx ↔ JSON 일치만 검사")
    parser.add_argument("--xlsx-only", action="store_true", help="JSON 내보내기/검사 없이 OfficialCatalog.xlsx만 처리")
    args = parser.parse_args(argv)

    try:
        headers_by_table, rows_by_table, report = collect_staging_tables(args.staging.resolve())
    except ValueError as err:
        print(err, file=sys.stderr)
        return 1

    total_rows = sum(len(rows_by_table[t]) for t in CATALOG_TABLES)
    if args.check:
        diffs = compare_workbook(args.xlsx.resolve(), headers_by_table, rows_by_table)
        if diffs:
            for d in diffs:
                print(f"[DIFF] {d}", file=sys.stderr)
            return 1
        print(
            f"OfficialCatalog.xlsx check OK: {len(CATALOG_TABLES)} tables, {total_rows} rows, "
            f"resolved={report['resolved_internal_references']}, pending={len(report['pending_external_references'])}"
        )
        if args.xlsx_only:
            return 0
        return run_export(args.xlsx.resolve(), args.out.resolve(), check=True)

    write_official_workbook(args.xlsx.resolve(), headers_by_table, rows_by_table)
    print(
        f"Wrote {args.xlsx.resolve()}: {len(CATALOG_TABLES)} tables, {total_rows} rows, "
        f"resolved={report['resolved_internal_references']}, pending={len(report['pending_external_references'])}"
    )
    if args.xlsx_only:
        return 0
    return run_export(args.xlsx.resolve(), args.out.resolve(), check=False)


if __name__ == "__main__":
    sys.exit(main())
