# IP-00 구현 계획 인덱스

## 문서 목적 및 적용 범위

승인된 신규 MVP의 구현 범위와 의존성, 검증 계약의 추적 기준을 정리한다. 현재 단계는 공식 기준 후보 검토이며 SETUP-10과 착수 승인이 필요하다.

## 공식 기준 문서 및 우선순위

RP는 기획과 요구사항, RD는 상세 동작, PM은 운영 정책, IP는 구현 계획을 담당한다. 적용 영역별 정본을 확인하고 충돌이 있으면 관련 작업을 차단한 뒤 PM 검토와 사용자 승인을 받는다. [RP-06](../replan/RP-06_최종_기획_확정.md) · [RD-00](../redesign/RD-00_전체_세부_설계_계획.md) · [PM 인덱스](../pm/PM-00-index.md)

## 구현 계획 기준 버전

SETUP-08B-06 승인 ZIP과 SETUP-07·08P 승인 기록을 기준으로 한다. 기준 SHA와 파일별 변환 근거는 [기준 명세](data/baseline-manifest.json)에 있다.

## IP 문서 구성 및 참조 관계

- [구현 범위와 레거시 활용](IP-01-scope-and-reuse.md)
- [Milestone 계획](IP-02-milestones.md)
- [제품 작업 분해](IP-03-work-breakdown.md)
- [의존성 관리](IP-04-dependencies.md)
- [요구사항과 검증 추적](IP-05-test-traceability.md)
- [승인 게이트](IP-06-acceptance-gates.md)
- [GitHub 전환 계획](IP-07-github-transition.md)
- [승인과 기준 이력](IP-08-approval-history.md)

## 구조화 데이터 인덱스

- [baseline-manifest.json](data/baseline-manifest.json)
- [duplicate-responsibility.json](data/duplicate-responsibility.json)
- [external-dependencies.json](data/external-dependencies.json)
- [historical-test-mapping.json](data/historical-test-mapping.json)
- [milestones.json](data/milestones.json)
- [operating-rules.json](data/operating-rules.json)
- [pending-ready-checks.json](data/pending-ready-checks.json)
- [product-dependencies.csv](data/product-dependencies.csv)
- [rc-mapping.json](data/rc-mapping.json)
- [rp-traceability.json](data/rp-traceability.json)
- [work-items.json](data/work-items.json)

## 프로젝트 규모 및 진척률 산정

| 항목 | 승인값 |
| --- | --- |
| 역사적 제품 작업 기록 | 159 |
| 유효 제품 작업 (MS-08 재편 목표) | 151 |
| 흡수 제품 작업 (이력·HOLD 보존, 완료 집계 제외) | 8 |
| 기존 완료 제품 작업 (MS-01~MS-07 보존) | 113 |
| 유효 미완료 제품 작업 | 38 |
| 별도 설계 (DESIGN-UI-01, MS-10의 시각 설계 작업) | 1 |
| 등록 기록 전체 (역사 제품 159 + 별도 설계 1) | 160 |
| Milestone | 12 |
| 제품 의존성 | 366 |
| 외부 차단 | 18 |
| 전체 연결 | 384 |
| 최대 동시 구현 | 1 |
| 초기 Backlog 예정 (최초 등록 기준) | 133 |
| Ready | 0 |

유효한 완료 제품 Issue 수를 유효한 제품 Issue 수로 나눈다. DESIGN-UI-01, SETUP 관리용 #128, 그리고 `REVISION-MS08-DOCS-01` 흡수 작업 8개는 유효 제품 완료 집계에서 제외한다. 재편 후 계산상 완료율은 `113/151 (74.83%)`이나 이는 계획 분모 변경에 따른 수치이며 제품 개발 성과 증가가 아니다. 실제 GitHub Issue·Projects 재편 실행과 PM 무결성 검증이 완료되기 전까지 공식 운영 진행률은 `113/159 (71.07%)`로 유지한다. MS-07은 제품 작업 수 기준 `21/21`이나 공식 마일스톤 종료는 미승인 상태다.

## 구현 계획 변경 관리

변경 사유와 전후 기준, 승인 근거를 보존한다. 관련 Issue 영향 및 전체 의존성 그래프를 확인하고 공식 승인과 검증을 거쳐 반영한다.

| ID | 기준 |
| --- | --- |
| DOC-01 | 본문 한국어, 파일명 영문 |
| DOC-02 | 승인 내용만 공식 기준으로 기록 |
| DOC-03 | 미확정 내용 별도 표시 |
| DOC-04 | RP/RD/PM 원문 중복 최소화 |
| DOC-05 | 문서 간 상대 경로 링크 |
| DOC-06 | Markdown과 구조화 데이터 집계 일치 |
| DOC-07 | 실시간 상태는 Projects 관리 |
| DOC-08 | 실행 증거 없는 PASS 금지 |
| DOC-09 | 변경 사유와 승인 이력 보존 |
| DOC-10 | 공식 설계 임의 변경 금지 |

| ID | 기준 |
| --- | --- |
| SRC-01 | 승인 ZIP 수정 및 덮어쓰기 금지 |
| SRC-02 | 원본 및 내부 해시 보존 |
| SRC-03 | 장기 보존 위치 유지 |
| SRC-04 | 추출 데이터 출처 기록 |
| SRC-05 | 승인 범위와 의미 보존 |
| SRC-06 | 마스터와 배치 전체 중복 등록 금지 |
| SRC-07 | 공식 계획과 실시간 상태 분리 |
| SRC-08 | 등록 시 승인된 전체 본문 사용 |
| SRC-09 | 미확정 테스트와 RC 상태 유지 |
| SRC-10 | 데이터 변경 영향 분석과 승인 |
| SRC-11 | Markdown과 데이터 정합성 검증 |
| SRC-12 | 원본 손실 시 임의 재구성 금지 |
| SRC-13 | RP는 제품 기획 및 요구사항 |
| SRC-14 | RD는 게임 동작과 상세 설계 |
| SRC-15 | PM은 운영 정책 |
| SRC-16 | IP는 구현 계획과 작업 분해 |
| SRC-17 | Issue는 현재 승인 범위 |
| SRC-18 | Projects는 실시간 Status·Priority·Size |
| SRC-19 | PR·Git은 실제 변경 |
| SRC-20 | CI·QA는 실제 검증 증거 |
| SRC-21 | 채팅의 논의 및 승인 요청과 공식 반영을 구분 |
| SRC-22 | 동일 정보의 중복 원본 관리 금지 |
| SRC-23 | 문서 작성일로 충돌 해소 금지 |
| SRC-24 | 공식 기준 충돌 시 관련 작업 차단 |
| SRC-25 | 설계 변경과 구현 결함 구분 |
| SRC-26 | 영향이 있는 문서만 수정 |
| SRC-27 | 계획 변경이 관련 Issue에 미치는 영향 검토 |
| SRC-28 | 의존성 변경 시 전체 그래프 검증 |
| SRC-29 | 초기 승인값과 현재 운영값 구분 |
| SRC-30 | 변경 전후 기준과 승인 이력 보존 |
| SRC-31 | 공식 PM 정책과 충돌하는 규칙 금지 |
| SRC-32 | 공식 반영 및 검증 전 완료 처리 금지 |

## 문서 읽기 및 작업 착수 절차

IP-01로 MVP 경계를, IP-02~04로 범위와 선행 작업을 확인한다. IP-05~06의 계약 및 게이트를 검토한 뒤 사용자가 착수를 승인한다. ChatGPT PM이 공식 기준, 영향, 작업 추천과 인수인계를 정리하고 개발 담당은 승인 범위의 변경·검증·보고를 수행한다.
