import argparse
import csv
import hashlib
import io
import json
import re
import zipfile
from collections import Counter
from graphlib import TopologicalSorter
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
IP = ROOT / "docs/implementation"
DATA = IP / "data"
PREFIX = "DarkLegion_08B06_"
MAPPINGS = {
    "product-dependencies.csv": "product_dependencies.csv",
    "external-dependencies.json": "external_dependencies.json",
    "rp-traceability.json": "rp_traceability.json",
    "historical-test-mapping.json": "historical_test_mapping.json",
    "rc-mapping.json": "rc_mapping.json",
    "duplicate-responsibility.json": "duplicate_responsibility.json",
    "operating-rules.json": "operating_rules.json",
    "pending-ready-checks.json": "pending_ready_checks.json",
}
MILESTONE_SOURCES = {
    "MS-01": ("Core·공통 데이터 기반", ("IMP-008", "IMP-037C")),
    "MS-02": ("전투 시스템", ("IMP-018",)),
    "MS-03": ("플레이어·카드·클래스 시스템", ("IMP-027",)),
    "MS-04": ("런 진행·경제·프로필 시스템", ("IMP-035",)),
    "MS-05": ("콘텐츠 데이터 시스템", ("IMP-044",)),
    "MS-06": ("저장 및 복원 시스템", ("IMP-049A", "IMP-049B")),
    "MS-07": ("UI·아트·연출 시스템", ("IMP-059A", "IMP-059B")),
    "MS-08": ("시뮬레이터·밸런스 시스템", ("IMP-064",)),
    "MS-09": ("통합 QA·빌드 시스템", ("IMP-065", "IMP-066", "IMP-067", "IMP-068", "IMP-069", "IMP-070")),
}
HEADINGS = {
    "scope": "작업 포함 범위",
    "exclusions": "작업 제외 범위",
    "completion": "완료 조건",
    "official_basis": "공식 RP/RD 및 PM 정책 근거",
}

def digest(payload):
    return hashlib.sha256(payload).hexdigest()


def canonical_text(payload):
    return payload.replace(bytes((13, 10)), bytes((10,)))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sections(body):
    pieces = re.split(r"^## ([^\n]+)\n", body, flags=re.M)
    return {title.strip(): value.strip() for title, value in zip(pieces[1::2], pieces[2::2])}


def csv_edges(raw):
    rows = list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))
    edges = [(r["IMP_ID"], p.strip()) for r in rows for p in r["Prerequisites"].split(",") if p.strip()]
    require(len(edges) == len(set(edges)), "제품 의존성 CSV에 중복 연결")
    return [r["IMP_ID"] for r in rows], set(edges)


def project(zip_path, expected_sha):
    require(digest(zip_path.read_bytes()) == expected_sha, "승인 ZIP SHA-256 불일치")
    with zipfile.ZipFile(zip_path) as archive:
        require(archive.testzip() is None, "ZIP CRC 오류")
        checksums = dict((filename, checksum) for checksum, filename in
                         (line.split(maxsplit=1) for line in archive.read("SHA256SUMS.txt").decode().splitlines()))
        require(len(archive.namelist()) == len(checksums) + 1 and set(checksums) == set(archive.namelist()) - {"SHA256SUMS.txt"}, "ZIP 해시 명세 파일 집합 불일치")
        require(all(digest(archive.read(name)) == checksum for name, checksum in checksums.items()), "ZIP 내부 SHA-256 불일치")
        master = json.loads(archive.read(PREFIX + "master_registration.json"))
        source_issues = {item["id"]: item for item in master["issues"]}
        batch_names = [n for n in checksums if n.endswith("_registration.json") and n != PREFIX + "master_registration.json"]
        batch = [item for n in batch_names for item in json.loads(archive.read(n))["issues"]]
        require(len(batch) == len(source_issues) == len(master["issues"]) and {item["id"]:item for item in batch} == source_issues, "승인 배치와 마스터가 다름")
        work = []
        for i, item in source_issues.items():
            fields = sections(item["body"])
            row = {key: item[key] for key in ("id", "title", "milestone", "type", "areas", "priority", "size", "test_types", "test_refs")}
            row.update(product_issue=i.startswith("IMP-"), **{key:fields[heading] for key,heading in HEADINGS.items()})
            row["ready_check"] = i
            work.append(row)

        milestones = []
        for milestone, (goal, checks) in MILESTONE_SOURCES.items():
            members = [row["id"] for row in work if row["milestone"] == milestone]
            require(set(checks) <= set(members), f"{milestone} 통합 검증 근거가 해당 단계에 없음")
            prerequisites = sorted({p for i in members for p in source_issues[i]["prerequisites"] if p not in members})
            milestones.append(dict(id=milestone, goal=goal, work_items=members, prerequisite_work_items=prerequisites,
                                   integration_evidence=[dict(id=i, completion=sections(source_issues[i]["body"])[HEADINGS["completion"]]) for i in checks],
                                   close_gate="유효 Issue 완료, 단계 통합 검증 및 필수 CI 통과, 차단 결함 해소, PM PASS 및 사용자 승인 후 종료 기록"))
        data = {dest: canonical_text(archive.read(PREFIX + source)) if dest.endswith(".csv") else json.loads(archive.read(PREFIX + source))
                for dest, source in MAPPINGS.items()}
        data.update({"work-items.json": {"max_parallel_implementation": master["max_parallel_implementation"], "items": work},
                     "milestones.json": {"milestones": milestones}})
        return data, checksums


def load_data():
    return {name: canonical_text((DATA / name).read_bytes()) if name.endswith(".csv") else json.loads((DATA / name).read_bytes())
            for name in (*MAPPINGS, "work-items.json", "milestones.json")}


def validate(data, manifest):
    items = data["work-items.json"]["items"]
    ids = {row["id"]: row for row in items}
    all_products = {i for i, row in ids.items() if row["product_issue"]}
    absorbed_products = {i for i in all_products if ids[i].get("status") == "absorbed"}
    products = all_products - absorbed_products
    active_ids = products | (set(ids) - all_products)
    counts = manifest["baseline_counts"]
    expected_hist = counts.get("historical_product", counts["product"])
    expected_abs = counts.get("absorbed_product", 0)
    require(len(ids) == len(items) and len(all_products) == expected_hist and len(products) == counts["product"] and len(absorbed_products) == expected_abs and len(ids) - len(all_products) == counts["design"], "DATA-01~02 작업 ID 및 분류")
    require(all(re.fullmatch(r"IMP-\d{3}[A-Za-z0-9]*", i) for i in all_products) and set(ids) - all_products == {"DESIGN-UI-01"}, "DATA-01~02 ID 형식")
    absorbed_map = manifest.get("absorbed_products", {})
    require(set(absorbed_map) == absorbed_products, "DATA-01~02 흡수 작업 집합 불일치")
    for aid, rep in absorbed_map.items():
        require(ids[aid].get("absorbed_into") == rep and rep in products and ids[aid]["milestone"] == ids[rep]["milestone"], f"DATA-01~02 흡수 매핑 무결성: {aid}->{rep}")
    require(ids["DESIGN-UI-01"]["milestone"] is None and data["work-items.json"]["max_parallel_implementation"] == counts["parallel"], "별도 설계 및 동시 구현 기준")
    groups = data["milestones.json"]["milestones"]
    require(len(groups) == len(counts["milestones"]) and Counter(ids[i]["milestone"] for i in products) == counts["milestones"], "DATA-03 Milestone 분포")
    require(Counter(ids[i]["milestone"] for i in absorbed_products) == counts.get("absorbed_milestones", {}), "DATA-03 흡수 Milestone 분포")
    require(all(set(g["work_items"]) == {i for i in products if ids[i]["milestone"] == g["id"]} for g in groups), "DATA-03 Milestone 배정 집합")
    for g in groups:
        expected_g_abs = {i for i in absorbed_products if ids[i]["milestone"] == g["id"]}
        actual_g_abs = {e["id"]: e["absorbed_into"] for e in g.get("absorbed_work_items", [])}
        require(set(actual_g_abs) == expected_g_abs and all(actual_g_abs[i] == absorbed_map[i] for i in expected_g_abs), f"DATA-03 {g['id']} 흡수 작업 기록")
    require(all(x["type"] in {"feature", "bug", "test", "docs", "refactor", "chore", "analysis"} and
                set(x["areas"]) <= set("core battle enemy card monster status run meta data save ui sim".split()) and
                x["priority"] in {"P0", "P1", "P2", "P3"} and x["size"] in {"S", "M", "L", "XL"} and
                all(x[k] for k in HEADINGS) and x["ready_check"] == x["id"] for x in items), "DATA-04 메타데이터 및 범위")
    active_items = [x for x in items if x["id"] in active_ids]
    require(Counter(x["priority"] for x in active_items) == counts["priority"] and Counter(x["size"] for x in active_items) == counts["size"], "DATA-04 유효 Priority·Size")
    if "historical_priority" in counts and "historical_size" in counts:
        require(Counter(x["priority"] for x in items) == counts["historical_priority"] and Counter(x["size"] for x in items) == counts["historical_size"], "DATA-04 역사 Priority·Size")
    require(all(ids[i]["type"] == "feature" for i in manifest["approved_features"]), "DATA-04 승인 유형")
    completed = manifest["completed_products"]
    require(len(completed) == counts["completed"] and absorbed_products.isdisjoint(completed) and all(i in products and ids[i]["milestone"] == m for i, m in completed.items()), "DATA-16 완료 작업 보존")
    csv_ids, edges = csv_edges(data["product-dependencies.csv"])
    require(len(csv_ids) == len(products) and set(csv_ids) == products and len(edges) == counts["product_dependencies"] and all(t != j and j in products for t, j in edges), "DATA-05 제품 연결")
    external = data["external-dependencies.json"]
    ext = {(r["issue_id"], r["blocker"]) for r in external["edges"]}
    require(len(ext) == len(external["edges"]) == counts["external_dependencies"] and ext == {(i, "DESIGN-UI-01") for i in external["reverse_blocks"]} and all(i in products for i, _ in ext), "DATA-06 외부 연결과 역참조")
    require(external["product_edge_count"] == counts["product_dependencies"] and external["external_edge_count"] == counts["external_dependencies"] and external["combined_edge_count"] == counts["product_dependencies"] + counts["external_dependencies"], "DATA-06 외부 연결 집계 일치")
    require({i for i, _ in ext} == {i for i in products if ids[i]["milestone"] == "MS-10"}, "DATA-06 MS-10 아트 작업만 외부 차단")
    require(len(edges | ext) == counts["product_dependencies"] + counts["external_dependencies"], "DATA-07 전체 연결")
    graph = TopologicalSorter({i: {j for t, j in edges | ext if t == i} for i in active_ids})
    require(len(tuple(graph.static_order())) == len(active_ids), "DATA-07 DAG 또는 누락 참조")
    require(all(set(g["prerequisite_work_items"]) == {p for i, p in edges if i in g["work_items"] and p not in g["work_items"]} for g in groups), "DATA-03 단계별 선행 연결")
    rp = {r["id"]: r for r in data["rp-traceability.json"]["entries"]}
    require(len(rp) == len(data["rp-traceability.json"]["entries"]) == counts["rp"] and all(r["rd_links"] for r in rp.values()), "DATA-08 RP 근거")
    for req, links in manifest["approved_rp"].items():
        require(set(rp[req]["approved_issue_scope"]) == set(links) and set(links) <= products, f"DATA-08 {req} 승인 연결")
    hist = data["historical-test-mapping.json"]
    require(hist["status_counts"] == counts["history"] and len(hist["entries"]) == counts["history"]["VERIFIED"] + counts["history"]["CANDIDATE"] and len(hist["supplemental_rd04"]) == counts["rd04"] and not hist["actual_tests_run"], "DATA-09 역사 테스트 범위")
    rc = data["rc-mapping.json"]
    approved_rc = set(manifest.get("approved_rc_contracts", []))
    require(len({r["group_id"] for r in rc["entries"]}) == counts["rc"] and approved_rc <= {r["group_id"] for r in rc["entries"]}, "DATA-10 RC 계약 집합")
    for r in rc["entries"]:
        if r["group_id"] in approved_rc:
            require(r["mapping_status"] == "CONFIRMED" and r.get("original_contract") is None and bool(r.get("approved_contract")) and r.get("primary_implementation_imp") in products and r.get("integration_verification_imp") in products, f"DATA-10 승인 RC 계약 {r['group_id']}")
            if r["group_id"] in {"RC-UI30", "RC-UI31"}:
                require(r["primary_implementation_imp"] == "IMP-099" and r["integration_verification_imp"] == "IMP-099" and r.get("final_integration_verification_imp") == "IMP-067" and r["approved_contract"].get("historical_original_present") is False, f"DATA-10 RC-UI30·31 공통 대체 계약 {r['group_id']}")
        else:
            require(r["mapping_status"] == "UNRESOLVED", f"DATA-10 미승인 RC 상태 {r['group_id']}")
    require("RC-UI30" in ids["IMP-099"]["test_refs"] and "RC-UI31" in ids["IMP-099"]["test_refs"], "DATA-10 IMP-099 RC-UI30·31 승계 참조")
    require("RC-SAVE-16" in ids["IMP-046"]["test_refs"] and "RC-SAVE16" in ids["IMP-049B"]["test_refs"] and not any(t.startswith("RC-PLAN") for x in items for t in x["test_refs"]), "DATA-10 승인된 보류 표기")
    dup = data["duplicate-responsibility.json"]
    dup_refs = {r["test_ref"]: {a["issue_id"] for a in r["assignments"]} for r in dup["entries"]}
    require(dup["retained_assignments"] == counts["duplicate_retained"] and len(dup["new_assignments"]) == counts["duplicate_new"] and all({i for i, x in ids.items() if t in x["test_refs"]} == owners for t, owners in dup_refs.items()), "DATA-11 중복 책임")
    for t, owners in manifest["approved_t21"].items():
        require({i for i, x in ids.items() if t in x["test_refs"]} == set(owners), f"DATA-11 {t} 승인 배정")
    require(all(f"T21-{i:02}" in ids["IMP-064"]["test_refs"] for i in range(1, 17)), "DATA-11 IMP-064 회귀 참조")
    rules = data["operating-rules.json"]
    require(len({r["id"] for r in rules["rules"]}) == counts["operating_rules"] and rules["official_policy_count"] == counts["pm"], "DATA-12 운영 기준")
    pending = data["pending-ready-checks.json"]
    pending_by_id = {r["issue_id"]: r for r in pending["issues"]}
    require(set(pending_by_id) == set(ids) and pending["ready_issue_count"] == 0 and not pending["registration_ready"] and not pending["implementation_ready"], "Ready 전 미해결 추적")
    for aid, rep in absorbed_map.items():
        require(pending_by_id[aid].get("status") == "ABSORBED" and pending_by_id[aid].get("absorbed_into") == rep, f"Ready 흡수 상태 불일치: {aid}")
    for pid in products:
        expected_p = {p for t, p in edges if t == pid}
        require(set(pending_by_id[pid]["prerequisites"]) == expected_p, f"Ready 선행 동기화 불일치: {pid}")
    require(len(manifest["members"]) == manifest["zip_members"] - 1 and set(manifest["data_sources"]) == set(data), "DATA-14 원본 추적")
    require(all(digest(canonical_text((DATA / n).read_bytes())) == sha for n, sha in manifest["file_hashes"].items()) and set(manifest["file_hashes"]) == set(data), "DATA-15 기준 승인 파일 해시")
    docs = manifest["documents"]
    require({p.name for p in IP.glob("IP-*.md")} == set(docs), "DOC-01 문서 파일 집합")
    published_ids = set()
    management = set()
    for filename, headings in docs.items():
        body = (IP / filename).read_text(encoding="utf-8")
        require(re.findall(r"^## (.+)$", body, re.M) == headings, f"DOC-06 {filename} 상위 목차")
        for target in re.findall(r"\]\(([^)\s]+)\)", body):
            if not target.startswith(("https://", "#")):
                require((IP / target.split("#")[0]).is_file(), f"DOC-05 {filename}: {target}")
        published_ids.update(re.findall(r"^\| (IMP-\w+) \|", body, re.M))
        management.update(re.findall(r"^\| ((?:DOC|DATA|SRC)-\d\d) \|", body, re.M))
    require(published_ids == products and len(management) == counts["management_rules"], "DATA-13 Markdown 작업·관리 기준 집계")
    expected_rows = {(x["id"], x["title"], x["type"], "/".join(x["areas"]), x["priority"], x["size"]) for x in items if x["id"] in products}
    table = (IP / "IP-03-work-breakdown.md").read_text(encoding="utf-8")
    actual_rows = {tuple(c.strip() for c in l.split("|")[1:-1]) for l in table.splitlines() if l.startswith("| IMP-")}
    require(actual_rows == expected_rows, "DATA-13 작업표 값 차이")
    documented_absorbed = set(re.findall(r"^\| \[흡수\] (IMP-\w+) \|", table, re.M))
    require(documented_absorbed == absorbed_products, "DATA-13 흡수 작업표 추적 누락")


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--approved-zip", type=Path)
    args=parser.parse_args()
    try:
        manifest=json.loads((DATA/"baseline-manifest.json").read_bytes())
        data=load_data()
        validate(data,manifest)
        print("PASS IP 문서·DATA-01~16 내부 정합성")
        if args.approved_zip:
            original, members=project(args.approved_zip,manifest["zip_sha256"])
            require(data==original and members==manifest["members"], "공식 데이터 변환 및 원본 해시 사전과 불일치")
            print(f"PASS 승인 원본 1개, 내부 파일 {len(members)}개, 공식 데이터 {len(original)+1}개 대조")
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
        parser.exit(1,f"FAIL {error}\n")


if __name__=="__main__":
    main()
