# DarkLegion — 전체 프로젝트 독립 분석 및 추가 작업 발굴 보고서 (REVISION-AUDIT-01 EXEC-03)

## 1. 문서 메타데이터

| 항목 | 값 |
|---|---|
| 실행 ID | REVISION-AUDIT-01 EXEC-03 |
| 문서 상태 | 독립 분석 결과 — PM 검수 대기 |
| 대체 관계 | EXEC-01·EXEC-02를 대체하는 통합 실행 결과 |
| 작성 | Claude (Claude Code Cloud, 읽기 전용 정적 분석) |
| 작성일 | 2026-12-21 |
| 재사용 근거 | EXEC-01 요약, 지시서 §6·§7 PM 분석 근거, EXEC-01 세션 중 수집한 읽기 전용 자료(아래 §3) |
| 복원본 여부 | 이전 보고서의 복원본이 아님. 이번 실행에서 근거를 다시 확인해 새로 작성 |
| 발견 ID 체계 | RA-F01~04 유지, 신규 발견은 RA3-F001부터 |
| 작업 ID 정책 | 공식 작업 ID·Issue 번호를 새로 발급하지 않음. 신규 작업 후보는 임시 ID `RA3-W##` 사용 |
| EXEC-04 보완 | REVISION-AUDIT-01 EXEC-04 FINAL INDEPENDENT AUDIT SUPPLEMENT (2026-12-21). 같은 파일을 갱신, §37~§53 추가, 원문 절은 보존하고 안내 줄만 추가 |
| EXEC-04 문서 상태 | 최종 독립 분석 보완 — PM 검토 대기. 최종 판정은 §53.1 |

## 2. 분석 기준선

| 항목 | 값 | 확인 방법 |
|---|---|---|
| develop HEAD | `9d03bd2adc2ecb92268856eb403b34761ba62004` | `git ls-remote origin refs/heads/develop` (읽기 전용) — 기준선과 일치 |
| develop Tree | `1982203b2d88fcc88ca2b8c58fbdc1f29c520dc5` | 로컬 원격 추적 참조 `origin/develop^{tree}` — 일치 |
| main HEAD | `9d60458e5877d136888f56ea7d19b98e71591424` | `git ls-remote origin refs/heads/main` — 일치 |
| 실제 분석 대상 | develop 트리를 `git archive`로 저장소 밖에 푼 사본 (EXEC-01 세션에서 동일 Tree로 생성, 이번 실행에서 추가 Fetch 없음) | — |
| 기준선 변경 | 없음 | ls-remote 결과가 기준선과 동일 |
| 로컬 작업 브랜치 | `claude/wizardly-ride-7yfncw` (= main HEAD, 변경 없음) | `git status` |

이번 실행에서 Fetch·Pull·Checkout·Reset·Merge를 하지 않았다. GitHub에는 읽기 요청만 했다.

## 3. 기존 분석 요약 및 재사용 범위

- **EXEC-01 보고서 파일의 실제 상태**: 이 Cloud 세션의 스크래치 영역에 EXEC-01 보고서(`DarkLegion_REVISION-AUDIT-01_독립분석_보고서.md`, 스크래치 영역 최상위)와 develop 트리 사본, Issue/PR 덤프(386건)가 **남아 있었다.** EXEC-02가 다른 세션에서 실행되어 접근하지 못한 것으로 보인다. 지시서에 따라 회수 작업은 하지 않았고, 이번 보고서는 덮어쓰지 않도록 하위 폴더 `exec03/`에 같은 파일명으로 작성했다. EXEC-01 파일은 손대지 않았다.
- 재사용한 자료: develop 트리 사본(기준 Tree 동일), Issue/PR 목록 JSON(EXEC-01 시점 읽기 전용 조회), Issue 댓글 6건(#128·#131·#233·#247·#249·#383).
- 재사용한 판단: RA-F01~04의 정의. 이번 실행에서 코드 근거를 다시 확인했다(§22).
- 재사용하지 않은 것: EXEC-01의 P1 13건·추가 후보 19건·사용자 결정 11건의 번호 체계. 이번 결과로 새로 구성했다. EXEC-01 파일이 남아 있으므로 PM이 필요하면 직접 대조할 수 있다(§36 대조표).

## 4. 최신 기획 계약 및 접근 범위

- v0.5 기획서(REVISION-PLAN-01) 전문: **이번 Cloud 환경에서 접근 불가** (Antigravity 경로). 지시서 §4.4~4.7의 최신 기획 계약을 기준으로 사용했다. v0.5 전문 대조 여부는 UNVERIFIED.
- 최신 사용자 확정 기획(지시서 §4.4)은 재질문하지 않고 전제로 사용했다.
- 미확정 항목(지시서 §4.6)은 임의 확정하지 않고 §30 사용자 결정 또는 기술 권장으로 분류했다.
- REV-09~11: 원문 미확인. 임의 명칭을 부여하지 않았다.

## 5. 전체 공식 문서 분석

### 5.1 실제 문서 인벤토리 (develop 기준)

| 묶음 | 파일 수 | 크기 | 분석 수준 |
|---|---:|---:|---|
| RP-00~06 (`docs/replan`) | 7 | 약 210KB | RP-06 §1(F01~F114) 원문 전수 대조(EXEC-01 정독 + 이번 `rp-traceability.json` 114행 전수). RP-00~05는 목차·RD-22 §3 집계로만 확인 |
| RD-00~22 + RD-18 부록 (`docs/redesign`) | 24 | 약 1.66MB | **전 문서 목차(## 단위) 전수 확인.** 정독: RD-19 전문, RD-22 전문, RD-04 §9·§11, RD-05 §4, RD-07 §6, RD-20 §2·§5·§7·§8(EXEC-01). 나머지는 키워드 대조만 |
| TECH-01, TECH-01B (`docs/tech`) | 2 | 약 50KB | RD-22 §3의 TECH 73항목 집계와 키워드 대조만. **정독하지 않음** |
| PM-00~08 (`docs/pm`) | 9 | 약 31KB | **전문 정독** |
| IP-00~08 (`docs/implementation`) | 9 | 약 57KB | IP-00·01·02·04·05·06·07 전문 정독, IP-03·IP-08은 데이터 대조만 |
| 구현 계획 데이터 (`docs/implementation/data`) | 11 | — | work-items(142행)·milestones(9)·product-dependencies(141행/325연결)·external-dependencies(25)·pending-ready-checks(142)·rp-traceability(114) 전수 파싱. historical-test-mapping·rc-mapping·duplicate-responsibility는 구조·집계만 |
| 레거시 설계 (`docs/design` 00~45 + archive 3) | 49 | 약 3MB | 정본 선언 문구와 RP/RD 대체 표기 유무만 확인 |
| 기타 (`docs/DEV-10-12`, `DEV-13`, `DEV-15`, `QA_45노드`) | 4 | 약 13KB | 존재 확인만 |

### 5.2 문서별 책임과 최신 기획 충돌 (요약)

| 문서 | 책임 | 실제 Core | Unity 연결 | 최신 기획과의 충돌·누락 |
|---|---|---|---|---|
| RP-06 | 확정 기획 F01~F114 | 대부분 구현 | 일부만 | F02 "가로 일렬"은 A안과 표현상 일치하나 RD-20이 상하 2열로 구체화. F24(플레이어 공격 없음) 유지. F84·F85(분기 맵은 후속) → 최신 MS-09와 단계 정의 변경 필요. F105(카드 3타입) → 함정 도입 시 개정 필요 |
| RD-00 | 설계 계획 | — | — | §9 Post-MVP에 "가변 노드·분기 맵"이 들어 있음 → MS-09 편입 시 개정 |
| RD-01·02·03 | 판정·입력 잠금·공통 전제 | 구현(MS-01/02) | 입력 잠금 일부 | RD-03 §8·RD-07 Y07: 카드 문구를 `Cards_Text` 문자열 키로 조회 → 공식 ID용 문자열 표가 없음 (RA3-F007) |
| RD-04 | 전장·대기열·보스 | 구현 | 보스 본체 미표시 | §11 대상 모델에 "플레이어 본체·보스 본체" 독립 대상 존재 → Unity에 둘 다 독립 개체로 없음 |
| RD-05 | 공격·반격·턴 | `TryAttack` 구현 | **미연결** | §4 개별 공격 입력(공격자,대상) 계약 ↔ 제품은 턴 종료 일괄 공격 (RA3-F004). 자동 공격 버튼은 계약에 없음 |
| RD-06 | 도발·예고·AI | 구현 | 일반 적 예고만 | 보스 예고 미표시 |
| RD-07 | 카드 순환·타입·키워드 | 구현 | 손패·카드 사용 | §6 Y01 타입 3종 → 함정 없음 |
| RD-08 | 희생·토큰·회복·부활 | 구현 | 단일 대상만 | 다중 희생·공식 부활 카드 UI 미지원 (RA3-F006, RA3-F025) |
| RD-09 | 융합·진화 | 구현(공식) | 레거시 융합만 | RA3-F005 |
| RD-10 | 상태·버프·디버프 | 구현 | 맵 바 일부 | 레거시 저장이 지속 효과를 저장하지 않음 (RA-F03) |
| RD-11 | 맵·휴식·층 이동 | 구현 | 맵 표시는 공식 맵(FIX-QA-07), 휴식은 회복만 | 분기 맵 없음(후속), 휴식 버프·정화 미연결 |
| RD-12 | 보상·상점·이벤트 | 공식 흐름 구현 | **레거시 흐름 사용** | RA-F01, RA-F02, RA3-F003 |
| RD-13 | 해금·결과 | 구현 | **레거시 메타 사용** | RA3-F008, RA3-F010 |
| RD-14·21 | 밸런스 기준·평가 | DL-HBE v1 일부(IMP-081 미착수) | — | 시뮬레이터가 레거시 데이터 기반 (RA3-F020) |
| RD-15·16·17·18 | 콘텐츠·데이터 | 데이터 644행 구현 | 이름만 표시 | 마법·함정 전략용 카드 구성 부족 (RA3-F012), 텍스트 테이블 부재 |
| RD-19 | 저장 | v4/v3 구현 | **미연결** | §4는 "45칸 고유 ID·유형·후속" 저장을 요구하나 v4는 중간 휴식 위치만 저장 (RA3-F018) |
| RD-20 | UI | — | 일부 | §5 상하 2열(적 위·아군 아래) ↔ 기존 코드 좌우 배치 ↔ UI-REV01 상하 대치형 (RA3-F013) |
| RD-22 | 정합성 최종 검증 | — | — | 설계 PASS 선언. "제품 실행 0건"을 명시 → 제품 경로 검증 책임은 IMP-059A/067/068로 이관됨 |
| TECH-01/01B | 기술 결정 | — | — | 정독하지 않음 (§34) |
| PM-01~08 | 운영 | — | — | P42 RP/RD 정본 ↔ `CLAUDE.md`·game-design 스킬·`docs/design/README.md`의 `01` §7 정본 선언 충돌 (RA3-F017) |
| IP-01 | 범위·레거시 활용 | — | — | MVP 제외 12개 중 공격·방어 명령, 일괄 Resolve, 카드 강화(잔존 코드), 영구 융합, 소비 아이템(칸), Soul·Sigil, 융합 성소가 **Unity 제품 경로에 잔존** |
| IP-02 | Milestone | — | — | 9개 MS 구조 → 최신 12개 MS 구조로 개편 필요 |

## 6. 전체 요구사항 추적성

### 6.1 추적 데이터 자체의 상태

- `rp-traceability.json` 114행: `imp`(승인된 담당 작업) **0행 채움**, `verified_tests` **0행**, `mapping_status` CANDIDATE 113 / NOT_APPLICABLE 1, `trace_status` CANDIDATE 112 / APPROVED_SCOPE_LINKS 2, `integration_review_imp`는 114행 모두 IMP-069. 즉 **F→IMP 추적은 후보 수준이고, 요구사항 단위 검증 증거는 없다.** (근거 수준 CONFIRMED-STATIC)
- `pending-ready-checks.json`: 142행 모두 `PENDING`, `ready_issue_count 0`, `implementation_ready false`. GitHub에서는 93개가 종료되었다. 계획 데이터는 등록 시점 스냅숏으로 남아 있고 실시간 상태를 반영하지 않는다(DOC-07 설계 의도와 일치하지만, 재편 시 기준값으로 쓰면 안 됨).
- `external-dependencies.json` 내부 필드 `product_edge_count 288 / combined_edge_count 313`이 `product-dependencies.csv` 실측 325와 IP-00 승인값 325/350과 다르다 (RA3-F022).

### 6.2 RP-06 F01~F114 → Core → Unity 제품 연결 대조 (114행)

판정 기호: ✔ 충족 확인, △ 일부, ✖ 미충족/위반, — 해당 없음(NOT-APPLICABLE), ? 정적 확인 못 함(UNVERIFIED). Core 열은 담당 후보 IMP의 종료 상태와 코드 존재를 기준으로 했다.

| F | 요구사항(축약) | 담당 후보 IMP (Issue/상태) | Core | Unity 제품 연결 | 관련 발견 |
|---|---|---|---|---|---|
| F01 | 아군 몬스터 최대 4마리. | IMP-010 (#149 Closed) | ✔ | ✔ 4칸 | — |
| F02 | 가로 일렬 배치. | IMP-010 (#149 Closed) | ✔ | △ 좌우 배치(코드) ↔ RD-20 상하 2열 | RA3-F013 |
| F03 | 위치에 따른 능력치·공격 대상 제한 없음. | IMP-010 (#149 Closed) | ✔ | ✔ | — |
| F04 | 일반·정예 적군은 전투당 최대 10마리. | IMP-015 (#154 Closed) | ✔ | — | RA3-F019 (데이터상 최대 4) |
| F05 | 적군 동시 등장 최대 4마리. | IMP-015 (#154 Closed) | ✔ | ✔ | — |
| F06 | 대기 몬스터는 화면에 표시하지 않음. | IMP-015 (#154 Closed) | ✔ | ✔ | — |
| F07 | 적 몬스터 사망 시 대기 몬스터 즉시 등장. | IMP-015 (#154 Closed) | ✔ | ? | — |
| F08 | 적군은 카드·덱·손패를 쓰지 않음. 고유 능력과 행동 패턴을 씀. | IMP-016A (#155 Closed) | ✔ | — | — |
| F09 | 일반·정예 전투는 모든 적군 처치 시 승리. | IMP-015 (#154 Closed) | ✔ | ? | — |
| F10 | 보스 본체는 플레이어처럼 독립 본체로 존재. 기본 공격력 보유. | IMP-010 (#149 Closed) | ✔ | ✖ 보스 본체 미표시 | RA-F04 |
| F11 | 보스 본체와 별도로 하수인 슬롯 최대 4칸. | IMP-010 (#149 Closed) | ✔ | △ 하수인 4칸만 표시 | RA-F04 |
| F12 | 보스는 패턴에 따라 하수인을 지속 소환 가능. 전투당 10마리 제한은 보스전 지속 소환에 적용하지 않음. | IMP-010 (#149 Closed) | ✔ | ? | RA-F04 |
| F13 | 보스 하수인은 아군 몬스터가 살아 있어도 플레이어 본체 공격 가능. | IMP-016B (#156 Closed) | ✔ | — | — |
| F14 | 보스 본체의 기본 공격은 아군 몬스터가 없을 때만 플레이어에게 가능. | IMP-016B (#156 Closed) | ✔ | — | — |
| F15 | 보스 특수 능력은 위 공격 제한의 예외. | IMP-016B (#156 Closed) | ✔ | — | — |
| F16 | 보스 본체 처치 시 승리. | IMP-017 (#157 Closed) | ✔ | △ 일괄 공격이 보스를 칠 때만 | RA-F04 |
| F17 | 하스스톤 방식의 개별 즉시 공격. 공격 순서는 플레이어가 자유롭게 선택. 공격 사이에 카드 사용 가능. | IMP-012 (#151 Closed) | ✔ TryAttack | ✖ 미연결, 턴 종료 일괄 공격 | RA3-F004 |
| F18 | 직접 공격은 상호 피해. 본체 반격 피해는 본체 공격력에 따름. | IMP-013 (#152 Closed) | ✔ | △ | — |
| F19 | 스킬·특수 능력·광역 피해·지속 피해에는 반격 없음. | IMP-013 (#152 Closed) | ✔ | — | — |
| F20 | 상호 피해로 동시 사망 가능. | IMP-014 (#153 Closed) | ✔ | — | — |
| F21 | 일반 몬스터는 소환한 턴에 기본 공격 불가. 일부 몬스터는 즉시 공격 능력 보유 가능. | IMP-012 (#151 Closed) | ✔ | △ | — |
| F22 | 기본 공격 턴당 1회. 고유 다회 공격 몬스터는 턴당 2회(F100). 카드 효과에 의한 추가 공격·횟수 중 | IMP-012 (#151 Closed) | ✔ | △ 일괄 공격으로만 | RA3-F004 |
| F23 | 별도 방어 명령 없음. | IMP-012 (#151 Closed) | ✔ | ✖ 방어 명령 잔존 | RA3-F004 |
| F24 | 플레이어 본체는 기본 공격력·직접 공격 행동이 없음. | IMP-012 (#151 Closed) | ✔ | ✔ | — |
| F25 | 몬스터 HP 피해는 턴이 지나도 유지. | IMP-009 (#148 Closed) | ✔ | — | — |
| F26 | 전투 턴 제한 없음. 기존 30턴 강제 패배 규칙 제거. | IMP-011 (#150 Closed) | ✔ | ✔ | RA3-F032 |
| F27 | 도발은 몬스터 고유 능력. 방어형·공격형 구분. | IMP-012 (#151 Closed) | ✔ | ? | — |
| F28 | 직접 공격 시 도발 몬스터 우선. 여러 마리면 대상 자유 선택. | IMP-012 (#151 Closed) | ✔ | △ 일괄 공격 대상 지정 | RA3-F004 |
| F29 | 스킬·특수 능력은 도발 무시. | IMP-012 (#151 Closed) | ✔ | — | — |
| F30 | 일반 적군과 보스 하수인은 아군 몬스터가 있어도 플레이어 직접 공격 가능. 기본적으로 아군 몬스터 우선 공격 | IMP-012 (#151 Closed) | ✔ | — | — |
| F31 | 일반 공격·소환·버프/디버프·특수 공격 모두 사전 예고. | IMP-016A (#155 Closed) | ✔ | △ 보스 예고 없음 | RA-F04 |
| F32 | 디버프로 예정된 행동을 제한·차단 가능. | IMP-016B (#156 Closed) | ✔ | ? | — |
| F33 | 일반 광역 공격은 몬스터 대상. 특수 광역 공격은 플레이어 포함 가능. 플레이어 전용 특수 능력 가능. | IMP-016B (#156 Closed) | ✔ | — | RA3-F012 |
| F34 | 공격 대상 선택 확률과 예고 UI는 설계 단계로 이관. | IMP-016A (#155 Closed) | — | — | — |
| F35 | 스킬 카드와 몬스터 카드 모두 희생 조건·효과 보유 가능. | IMP-024A (#165 Closed) | ✔ | ✖ 다중 희생 입력 없음 | RA3-F006 |
| F36 | 희생 수량과 보상은 개별 카드에 따름. 공격력 증가·무작위 적 공격·드로우·몬스터 소환 등 다양한 효과 가능 | IMP-024A (#165 Closed) | ✔ | △ | RA3-F006 |
| F37 | 공통 희생 보상 없음. | IMP-024A (#165 Closed) | ✔ | ✔ 공통 희생 차단 | — |
| F38 | 전장 몬스터가 자체 스킬로 희생하는 기능 없음. | IMP-024A (#165 Closed) | ✔ | △ 희생 버튼 잔존(항상 거부) | RA3-F024 |
| F39 | 공격형 도발 몬스터는 반격 사망과 카드 효과에 의한 희생에도 사망 효과 발동. 융합 재료로 쓰이면 사망 효과 | IMP-024A (#165 Closed) | ✔ | — | — |
| F40 | 토큰은 카드·몬스터 효과로 생성. 일반 몬스터와 같은 슬롯·공격 규칙. 희생·융합 재료로 사용 가능. | IMP-040A (#196 Closed) | ✔ | ? | — |
| F41 | 토큰은 사망 시 소멸. 버린 카드 더미로 가지 않음. | IMP-040A (#196 Closed) | ✔ | — | — |
| F42 | 부활은 성자(HOL) 전용 클래스 능력 (결정 17·21 수정). 중립(NEU)도 부활을 쓸 수 없음. | IMP-024B (#166 Closed) | ✔ | ✖ 공식 부활 카드 선택창 미개방 | RA3-F025 |
| F43 | 부활 규칙: 사망한 일반 몬스터만 대상, 최대 HP로 부활, 기존 버프·디버프 초기화, 토큰 부활 불가, 빈 | IMP-024B (#166 Closed) | ✔ | △ | RA3-F025 |
| F44 | 일반적인 카드 순환(버린 더미 → 드로우 → 소환)을 통한 재소환은 모든 클래스가 가능. 부활과 구분. | IMP-021 (#162 Closed) | ✔ | — | — |
| F45 | 부활 비용, 대상 선택 조건, 부활 카드 구성, 카드 중복 방지 방식은 세부 설계에서 결정. | IMP-024B (#166 Closed) | ✔ | △ | RA3-F025 |
| F46 | 사령술사(NEC) | IMP-019 (#160 Closed) | ✔ | △ | RA3-F006 |
| F47 | 원소술사(ELE) | IMP-019 (#160 Closed) | ✔ | ✖ 공식 융합·원소 입력 없음 | RA3-F005 |
| F48 | 야수(BEA) | IMP-019 (#160 Closed) | ✔ | △ 진화 진행 비표시 | RA3-F029 |
| F49 | 성자(HOL) | IMP-019 (#160 Closed) | ✔ | △ | RA3-F025 |
| F50 | 중립(NEU) | IMP-019 (#160 Closed) | ✔ | ✔ 선택 불가 | — |
| F51 | 공통 | IMP-019 (#160 Closed) | ✔ | ✖ 레거시 융합이 전 클래스 허용 | RA3-F005 |
| F52 | 시작 덱 10장 = 기본 몬스터 5 + 기본 스킬 3 + 클래스 전용 카드 2. | IMP-038 (#190 Closed) | ✔ | ✖ 클래스 선택에 레거시 덱 표시 | RA3-F008 |
| F53 | 기본 카드 능력치·효과·비용은 클래스 간 동일. 이미지만 클래스별 차별화. | IMP-038 (#190 Closed) | ✔ | — | — |
| F54 | 기본 카드와 획득 가능한 공통 카드를 구분. | IMP-038 (#190 Closed) | ✔ | — | — |
| F55 | 모든 클래스 기본 크리스탈 턴당 3. 이월·턴별 자동 증가 없음. 카드·유물 효과로 추가 가능. | IMP-020 (#161 Closed) | ✔ | ✔ | — |
| F56 | 카드 레벨·희귀도는 내부 데이터로 유지, UI에서 숨김. | IMP-036 (#140 Closed) | ✔ | ? | — |
| F57 | 카드 강화 시스템 제거. | IMP-036 (#140 Closed) | ✔ | ✖ 레거시 이벤트 강화 실행 | RA-F01 |
| F58 | 전장 슬롯이 가득 차면 일반 추가 소환 불가. 자유로운 몬스터 제거·교체 불가. | IMP-023 (#164 Closed) | ✔ | ? | — |
| F59 | 턴 종료 시 미사용 손패는 버린 더미로(Ethereal 카드는 F111). 사용한 스킬 카드도 버린 더미로( | IMP-021 (#162 Closed) | ✔ | — | — |
| F60 | 살아 있는 몬스터는 드로우 대상에서 제외. 드로우 더미 소진 시 버린 더미를 섞어 재사용. | IMP-021 (#162 Closed) | ✔ | — | — |
| F61 | 사망한 몬스터를 다시 드로우해 소환하면 새 몬스터로 소환. | IMP-023 (#164 Closed) | ✔ | — | — |
| F62 | 전투형 디버프 | IMP-026A (#169 Closed) | ✔ | ? | — |
| F63 | 지속형 디버프 | IMP-026B (#170 Closed) | ✔ | ✖ 이어하기 시 소실 가능 | RA-F03 |
| F64 | 지속형 버프 | IMP-026B (#170 Closed) | ✔ | ✖ 이어하기 시 소실 가능 | RA-F03 |
| F65 | 지속형 버프 | IMP-026B (#170 Closed) | ✔ | △ | RA-F03 |
| F66 | 지속형 버프 | IMP-026B (#170 Closed) | ✔ | △ | RA-F03 |
| F67 | 저주 카드 | IMP-074 (#173 Closed) | ✔ | ? | — |
| F68 | 일반 | IMP-030A (#178 Closed) | ✔ | ✖ 승리 회복 없음 | RA3-F003 |
| F69 | 정예 | IMP-030A (#178 Closed) | ✔ | ✖ 승리 회복 없음 | RA3-F003 |
| F70 | 1·2·4층 보스 | IMP-030A (#178 Closed) | ✔ | △ | RA3-F003 |
| F71 | 3층 보스 | IMP-030A (#178 Closed) | ✔ | ✖ TOP 건너뛰기 허용 | RA3-F003 |
| F72 | 5층 보스 | IMP-030A (#178 Closed) | ✔ | ? | — |
| F73 | 모든 클래스가 유물 목록 공유. 클래스 전용 유물 없음. | IMP-030B (#179 Closed) | ✔ | ✖ 레거시 유물 혼입 | RA-F01/F02 |
| F74 | 일반 유물과 보스 전용 유물 목록 분리. | IMP-030B (#179 Closed) | ✔ | △ | — |
| F75 | 시작 시 일반 유물 랜덤 1개. 정예·상점·이벤트에서 일반 유물 획득. 보스 전용 유물은 보스 보상에서만. | IMP-030B (#179 Closed) | ✔ | ? | — |
| F76 | 같은 유물 중복 획득 불가. 보유 유물은 등장 목록에서 제외. 유물은 런 종료까지 유지. | IMP-030B (#179 Closed) | ✔ | ? | — |
| F77 | 휴식 | IMP-032B (#182 Closed) | ✔ | ✖ 회복만 | RA3-F009 |
| F78 | 휴식 배치 | IMP-029A (#176 Closed) | ✔ | ✔ FIX-QA-07 | — |
| F79 | 상점 | IMP-031 (#180 Closed) | ✔ | ✖ 레거시 상점 | RA-F02 |
| F80 | 상점 제거 | IMP-031 (#180 Closed) | ✔ | ✖ 공식 카드 제거 불가 | RA-F02 |
| F81 | 상점 갱신 | IMP-031 (#180 Closed) | ✔ | ✖ | RA-F02 |
| F82 | 이벤트 | IMP-032A (#181 Closed) | ✔ | ✖ 레거시 이벤트 | RA-F01 |
| F83 | 소비형 아이템 | - (-) | ✔ | △ 소비 아이템 칸 잔존 | RA3-F024 |
| F84 | 전체 5층. 후속 개발 단계에서 층별 노드 수 가변, 총 45노드 고정 규칙 제거. 초기 개발·기본 밸런스  | IMP-029A (#176 Closed) | ✔ 45노드 | ✔ | RA3-F018 (분기 맵 = MS-09) |
| F85 | 초기 밸런스 검증은 단일 경로(F114). 기본 4클래스 밸런스 검증 이후 가변 노드·분기형 맵 도입, 도입 | IMP-029A (#176 Closed) | ✔ | ✔ | RA3-F018 |
| F86 | 층마다 보스 1회, 총 5회. | IMP-029A (#176 Closed) | ✔ | ? | — |
| F87 | 3층 TOP 몬스터 획득 이후 4층 난이도 상승. | IMP-041A (#201 Closed) | ✔ | — | — |
| F88 | 층별 테마: 1층 죽음의 지하묘지, 2층 타락한 숲, 3층 저주받은 성소, 4층 타락한 성전, 5층 심연의  | IMP-041A (#201 Closed) | ✔ | ? | — |
| F89 | 공격 구성: 1~2층 기본 공격·몬스터 대상 광역 중심, 3층부터 플레이어 포함 특수 광역 등장, 4~5층  | IMP-041A (#201 Closed) | ✔ | — | — |
| F90 | 층 이동: 플레이어 HP 완전 회복, 지속형 버프·디버프 제거, 덱·골드·유물·런 내 영구 능력치 유지, 이 | IMP-029B (#177 Closed) | ✔ | ? | — |
| F91 | 영혼·인장 등 메타 재화 제거. 카드·유물 해금 시스템 제거. 런 외부 영구 능력치 성장 없음. | IMP-045B (#209 Closed) | ✔ | ✖ 영혼·인장 메타 사용 | RA3-F010 |
| F92 | 해금: 사령술사 기본 → 원소술사(사령술사 클리어) → 야수(원소술사 클리어) → 성자(야수 클리어) → 중 | IMP-034A (#185 Closed) | ✔ | ✖ 레거시 언락 구매 | RA3-F010 |
| F93 | 추가 난이도는 클래스별 독립 관리. 해당 난이도 클리어 시 다음 난이도 해금. 적 능력치 비율 증가 방식. | IMP-034A (#185 Closed) | — | — | — |
| F94 | 기본 난이도만 공식 밸런스 검증 대상. | IMP-064 (#256 Open) | — | — | RA3-F020 |
| F95 | 도전과제와 플레이 기록 유지. | IMP-034B (#186 Closed) | ✔ | △ 레거시 업적 수치 | RA3-F010 |
| F96 | 플레이어 HP 0이면 패배. 최종 보스 처치 시 클리어. 런 포기 시 그 런 종료. | IMP-033A (#183 Closed) | ✔ | ? | — |
| F97 | 프로그램 종료 시 저장, 이어하기 가능. | IMP-047 (#210 Closed) | ✔ v4 | ✖ 레거시 저장 | RA-F03 |
| F98 | 런 종료 시 덱·골드·유물·런 내 능력치 초기화. 클래스·난이도 해금과 도전과제 기록 유지. | IMP-033A (#183 Closed) | ✔ | △ | RA-F03 |
| F99 | 결과 화면: 클리어·패배·포기, 클래스·난이도, 도달 층·노드, 플레이 시간, 적·보스 처치 기록, 최종 덱 | IMP-057A (#245 Open) | ✔ | ✖ 레거시 결과 표시 | RA3-F010 |
| F100 | O1 | IMP-012 (#151 Closed) | ✔ | △ | RA3-F004 |
| F101 | O1 | IMP-013 (#152 Closed) | ✔ | — | — |
| F102 | O2 | IMP-020 (#161 Closed) | ✔ | — | — |
| F103 | O3 | IMP-026A (#169 Closed) | ✔ | — | — |
| F104 | O4 | IMP-026A (#169 Closed) | ✔ | — | — |
| F105 | O5 | IMP-074 (#173 Closed) | ✔ | — | RA3-F011 (함정 미포함) |
| F106 | O5 | IMP-074 (#173 Closed) | ✔ | — | — |
| F107 | O6 | IMP-019 (#160 Closed) | ✔ | △ | RA3-F005 |
| F108 | O6 | IMP-019 (#160 Closed) | ✔ | △ | RA3-F005 |
| F109 | O7 | IMP-025A (#167 Closed) | ✔ | ✖ 레거시 영구 융합 | RA3-F005 |
| F110 | 중립 범위 | - (-) | — | — | — |
| F111 | B-O1 | IMP-074 (#173 Closed) | ✔ | — | — |
| F112 | B-O2 | IMP-025B (#168 Closed) | ✔ | △ 진행 비표시 | RA3-F029 |
| F113 | B-O3 | IMP-024B (#166 Closed) | ✔ | ? | — |
| F114 | B-O4 | IMP-029A (#176 Closed) | ✔ | ✔ | — |

### 6.3 추적성 결과 집계

- Unity 제품 연결 기준: ✔ 13 · △ 26 · ✖ 25 · ? 18 · — 32 (위 표 기준, 스크립트로 집계).
- ✖ 25건 중 **22건이 "공식 Core는 있으나 Unity가 레거시 경로를 호출"** 유형이다(이벤트·상점·보상·저장·메타·융합·공격·부활). 나머지 3건(F10·F35·F77)은 입력·표시 자체가 없는 누락이다. 근본 원인 R1(§23).
- "설계만 존재" 유형: 분기 맵(F84·F85 후속부), 함정(최신 기획), 공식 텍스트(RD-03·07 Y07).
- "테스트만 존재" 유형: `TryAttack`(테스트 10개 파일, 제품 호출 0), `OfficialRunCheckpointSession`(EditMode 5개 파일, 제품 호출 0).
- "폐기 기능 잔존" 유형: F23·F57·F83·F91·F109 위반 경로.
- ? 18건은 이번 정적 분석에서 화면 단위 근거를 확보하지 못한 항목이다. 실행 검증 대상(§35).

## 7. 전체 Core 분석

경로 `DarkLegion/Assets/_Project/Scripts/Core` (111개 .cs, 53,963줄). 디렉터리별 규모와 판단:

| 영역 | 파일/줄 | 공식 구현 상태 | 레거시 잔존 | 판정 |
|---|---|---|---|---|
| AI | 4 / 1,247 | 적 의도·대상 선택(RD-06) | — | KEEP |
| Actions | 5 / 1,333 | Action Queue·FieldActions | — | KEEP |
| Battle | 16 / 5,150 | BattleContext, 개별 공격 `BattleContext.Attack.cs:42 TryAttack`, TurnFlow | `TurnFlow.cs:12 DefendShieldBase`, `:66~81` 턴 종료 방어 Shield·일괄 공격(주석 "임시 호환 정책, 최종 설계 아님") | MODIFY (일괄 공격·방어 제거) |
| Cards | 13 / 7,540 | 공식 효과 실행기, 희생·부활·융합(`EleFusion.cs`)·진화(`Evolution.cs`) | `Fusion.cs` FusionSystem(클래스 무관·영구 덱 변경) | KEEP + 레거시 융합 REMOVE |
| Damage/Status/Units/Random/Runtime | 11 / 2,594 | 공식 상태 8종·결정적 RNG | — | KEEP |
| Data | 20 / 14,223 | 공식 카탈로그 로더·스키마 검증·지문 | 레거시 `GameDataLoader`·`DesignDataFiles` | KEEP (레거시 로더는 정리 대상) |
| Field | 1 / 816 | 4+4+보스(`BattleField.cs:96-97,661`) | `SlotPosition` Extra1/2 | KEEP |
| Run | 22 / 10,418 | `OfficialShopFlow`·`OfficialEventFlow`·`OfficialRestFlow`·`BattleRewards`·`RunSettlement`·`RunPersistentEffects` | `ShopFlow`·`Events.cs EventFlow`·`RestFlow`(강화)·`RewardFlow` 레거시 분기·`SanctuaryFlow`·`ConsumableFlow`·`RunMode.TwoFloors`·`RunFlow.NewRun(mode = TwoFloors 기본값)` | 공식 KEEP / 레거시 REMOVE |
| Save | 9 / 8,136 | `OfficialRunSave`(v4)·`OfficialProfileSave`(v3)·`OfficialRunCheckpointSession`·`OfficialProfilePersistence` | `RunSave`(v1·v2)·`SaveFileStore`·`MetaSave`·`MetaProgression` | 공식 KEEP / 레거시는 제품 경로에서 분리 후 보존 정책에 따라 처리 |
| UI(세션) | 9 / 2,503 | `BattleScreenSession`(입력 잠금·선택 대기·부활 선택) | `ClassSelectScreenSession`·`MetaGrowthScreenSession`(메타 재화), `RestScreenSession` 강화 분기, `BattleScreenSession` 희생·융합·명령 입력 | MODIFY |

공통 인프라(결정론·실행 예산·비상 중단·체크포인트 원본 보호)는 MS-01·06에서 검증되었고 재개발 대상이 아니다.

## 8. 전체 Unity 분석

| 대상 | 실제 상태 | 근거 |
|---|---|---|
| 씬 | 빌드 씬 1개 `Assets/Scenes/SampleScene.unity`. 프로젝트 스크립트는 `RunMapView` 하나 | EXEC-01 GUID 확인 |
| 프리팹 | `Prefabs/UI/SharedScreenRoot.prefab`, `SharedActionButton.prefab` (IMP-050A) | 파일 목록 |
| 화면 구성 방식 | 모든 화면을 코드로 생성(uGUI). `BattleScreenView.BuildChrome()` 등 | `UI/BattleScreenView.cs:746~` |
| 진입·지휘 | `RunMapView`(1,514줄)가 타이틀·클래스 선택·맵·노드 화면·전투·보상·결과·정산·오류를 모두 지휘 | `UI/RunMapView.cs` |
| 데이터 로딩 | 공식 카탈로그(`OfficialCatalogRuntimeLoader.LoadRequired`) + **레거시 DesignData**(`BattleScreenView.LoadData()`, 이름·텍스트·소비 아이템·Meta_Currency) 이중 로딩 | `UI/RunMapView.cs:613~624` |
| 저장 | `new SaveFileStore(persistentDataPath/SaveData)` — 레거시 `save_slot_0.json`·`meta.json` | `UI/RunMapView.cs:623` |
| 공식 Core 호출 | 런 시작 `TryStartOfficialRun`, 전투 `RunBattle.StartOfficial`, 보상 `RewardFlow.ForBattle→ForOfficialBattle`, 맵 종류 `RunMap.KindOf(run)` → `run.Map` | `UI/RunMapView.cs:479`, `Core/Run/Rewards.cs:164`, `Core/Run/RunState.cs:768` |
| 레거시 Core 호출 | `EventFlow.Enter`, `_store.EnterShopAndPersist`(ShopFlow), `RestScreenSession`, `_store.CreateSettlement`(MetaProgression), `ClassSelectScreenSession(_store.LoadMeta())`, 융합 성소·소비 아이템·메타 성장 | `UI/RunMapView.cs:428, 895, 910, 972, 1077` |
| 공식 런 상태기계 | `OfficialRunCheckpointSession`·`OfficialEventFlow`·`OfficialShopFlow`·`OfficialRestFlow`·`OfficialProfilePersistence`·`RunSettlement`의 Unity 런타임 참조 **0건** (Editor 테스트 1건만 `OfficialEventFlow.Enter` 호출) | grep 결과 |
| 입력 | Input System + `InputSystemUIInputModule`. 단축키(RD-20 Space·1-0·Esc·D)는 확인하지 못함 | `BattleScreenView.cs:758~762` |
| 설정 | 화면 모드·해상도·수직 동기화. 오디오·속도·색약 없음 | `RunMapView` 설정 패널(EXEC-01) |
| 폰트 | `Font.CreateDynamicFontFromOSFont`(맑은 고딕 등) → 실패 시 `LegacyRuntime.ttf` | `BattleScreenView.cs:916~946` |
| 빌드 설정 | `companyName DefaultCompany`, `bundleVersion 1.0`, `usePlayerLog 1` | `ProjectSettings/ProjectSettings.asset:15,143` |
| ScriptableObject | 생성 SO 426개(3.5MB)는 런타임 로드 경로 없음(에디터 임포터·테스트만) | EXEC-01 grep |

## 9. 전체 화면 인벤토리

| 화면 | 존재 | 도달 | 공식 Core 연결 | 레거시 의존 | 저장·복원 | 최신 기획 적합성 | 관련 Issue | 6판정 |
|---|---|---|---|---|---|---|---|---|
| 타이틀 | ✔ | ✔ | — | 2층 버튼, 메타 성장 버튼 | 이어하기=레거시 슬롯 | 2층 제거 필요 | #236 | MODIFY |
| 클래스 선택 | ✔ | 5층 버튼만 | ✖ (공식 프로필 해금 미사용) | 영혼·인장, 레거시 시작 유물·덱 표시 | — | 공식 해금 연쇄 표시 필요 | #236 | MODIFY |
| 메타 성장 | ✔ | ✔ | ✖ | 전체가 레거시 | `meta.json` | F91 위반 | (없음) | REMOVE |
| 맵 | ✔ | ✔ | △ 공식 45슬롯 종류(FIX-QA-07) | 융합 충전 표시, 소비 아이템 칸 | 레거시 슬롯 | 단일 경로 유지 → MS-09 분기 UI로 교체 | #242 | MODIFY |
| 전투 | ✔ | ✔ | △ 공식 전투 컨텍스트 | 공격/방어 토글, 희생·융합 버튼, 일괄 공격 | 전투 진입 체크포인트(레거시) | 좌우 배치는 재사용 가능, 플레이어·보스 본체·개별 공격 필요 | #237~#241 | MODIFY |
| 전투 결과·보상 | ✔ | ✔ | △ 공식 후보 생성 | 간이 확정(회복 없음·TOP 건너뛰기) | RewardPending(레거시) | 공식 계약으로 교체 | #243 | REPLACE(연결) |
| 상점 | ✔ | 2~5층 | ✖ | `ShopFlow` 레거시 카드·유물 | 레거시 | 공식 상점으로 교체 | #243 | REPLACE(연결) |
| 이벤트 | ✔ | ✔ | ✖ | `EventFlow` 레거시 8종·강화·레거시 카드 | 레거시 `EventPending` | 공식 8종으로 교체 | #244 | REPLACE(연결) |
| 휴식 | ✔ | ✔ | △ 회복만 공식 | 강화 분기 코드 잔존, ContinueOnly 임시 | 레거시 RestPending | 버프·정화 추가 | #244 | MODIFY |
| 융합 성소 | ✔ | 공식 런에서는 사실상 미도달(공식 맵에 성소 없음) | ✖ | 전체 레거시 | 레거시 | MVP 제외 | (없음) | REMOVE |
| 런 결과·정산 | ✔ | ✔ | ✖ (`RunSettlement` 미사용) | 영혼·인장·누적 희생/융합/처형 수치 | 레거시 SettlementPending | F99 영수증으로 교체 | #245·#246 | REPLACE(연결) |
| 일시정지·포기 | ✔ | ✔ | △ | — | — | 유지 | #234 | KEEP/MODIFY |
| 설정 | ✔ | ✔ | — | — | ? | 오디오(MS-11)·속도(MS-10)·접근성 추가 | #247·#248 | MODIFY |
| 크레딧·종료 | ✔ | ✔ | — | — | — | 유지 | — | KEEP |
| 오류·재시도 | ✔ | ✔ | △ (레거시 저장 진단 코드) | SaveFileStore 진단 | — | 공식 저장 오류(SAVE-P3)와 연결 필요 | #246 | MODIFY |
| 덱·버림·소멸 더미 조회 | ✔ (전투 중) | ✔ | ✔ | — | — | 맵에서 런 덱 조회 없음 | #242/#243 | MODIFY |
| 카드 상세·설명 | △ 레거시 문구 | ✔ | ✖ (공식 문구 원천 없음) | `Cards_Text` | — | 공식 텍스트 필요 | #235·#239 | ADD(데이터)+MODIFY |
| 튜토리얼 | △ NEC 1층 노드 1만 | 조건부 | △ | 레거시 메타 `TutorialDone` | `meta.json` | 클래스별 안내 검토 | (없음) | MODIFY |
| 도감·통계 화면 | ✖ | — | 통계는 Core(`OfficialRunStatisticsDTO`) | — | — | MVP 범위 결정 필요 | (없음) | HOLD |
| 전투 기록(로그) | ✖ | — | 사건 목록 존재(RD-01) | — | — | 이미지 없는 MS-07 검증에 필요 | #249 분할 | ADD |

실행하지 않았으므로 "✔ 도달"은 코드상 진입 경로가 있다는 뜻이다.

## 10. 공식 데이터 분석

### 10.1 실제 행 수 대조 (16개 테이블, `DarkLegion/OfficialCatalog/*.json`)

| 테이블 | 기준 | 실제 | 열 | 비고 |
|---|---:|---:|---|---|
| CardDef | 182 | 182 | classId, cost, displayName, effectId/effectIds, exhaust, id, kind | 몬스터 90·스킬 87·저주 5. **EXEC-01 보고서의 "Monster 109 / Skill 68"은 잘못된 집계였다(정정).** 희생 카드 9장은 `effectIds = ["Sacrifice", …]` 형식 |
| AllyMonsterDef | 100 | 100 | atk, classId, def, displayName, effectId, hp, id, kind | 카드 연결 90 + 비카드 10 |
| EnemyDef | 25 | 25 | atk, def, displayName, floor, hp, id, kind | 효과 열 없음. `EFF.ENE.*`는 `EnemyDataSchema.cs:17` 접두어 규약으로 연결 |
| EncounterDef | 25 | 25 | enemyIds, queueEnemyIds, floor … | 편성 크기(전장+대기열) 1기 3 · 2기 10 · 3기 5 · 4기 7 → **최대 4**. F04 "최대 10"은 데이터상 쓰이지 않음 |
| BossPatternDef | 5 | 5 | steps, phaseMode, postStepsRepeat, recoveryRule … | — |
| EffectDef | 195 | 195 | branches, displayName, id, kind | 카드·몬스터·유물·노드 버프 참조 누락 0 |
| PoolDef | 16 | 16 | entries | 198개 항목 참조 누락 0 |
| ClassDef | 4 | 4 | baseCrystal 3, handLimit 10, startDeckSize 10 | 시작 HP 열 없음(RunState 상수) |
| StatusDef | 8 | 8 | — | Bind·Burn·CannotHeal·Poison·Shield·Stun·Vulnerable·Weak |
| RelicDef | 12 | 12 | effectId, limitScope, poolId … | — |
| EvolutionPathDef | 8 | 8 | fromMonsterId, outcomes(가중치) | 참조 누락 0 |
| **FusionRecipeDef** | 7 | 7 | materialAId, materialBId, resultMonsterId | 지시서의 "FusionPathDef"는 실제 이름이 FusionRecipeDef |
| FloorEffectDef | 1 | 1 | — | 성전 압박 |
| NodeBuffDef | 3 | 3 | — | — |
| EventDef | 8 | 8 | choices, weight, option1HpCost … | EVT_BLOOD_ALTAR 외 7종 |
| MapSlotTemplate | 45 | 45 | floor, position, encounterId, kind | 위치(1~9) 고정 |
| **합계** | **644** | **644** | | 기준선과 일치 |

### 10.2 참조 무결성 (스크립트 전수 검사)

CardDef→EffectDef 0 누락, AllyMonsterDef→EffectDef 0, RelicDef·NodeBuffDef→EffectDef 0, EncounterDef→EnemyDef(66개 참조) 0, MapSlotTemplate→EncounterDef 0, FusionRecipe→AllyMonster(21) 0, EvolutionPath→AllyMonster 0, 몬스터 카드→몬스터 정의(90) 0, PoolDef 항목(198) 0. **데이터 자체의 참조 결함은 발견하지 못했다.**

데이터에서 직접 참조되지 않는 효과 39개 중 22개는 코드가 ID로 연결한다. 나머지 17개(`EFF.ENE.*` 6, `EFF.MON.HOL.TP*` 등 몬스터 2단계 효과 7, `EFF.NEC.GK01/03/04/05` 4)는 접두어·`effectIds` 등 규약 기반 연결이어서 단순 문자열 검색으로 확인되지 않았다. 결함으로 단정하지 않는다(P3 추적성 개선, RA3-F033).

### 10.3 데이터 파이프라인

공식 Excel(17) → `tools` exporter → 공식 JSON(16) → `OfficialCatalogLoader`(검증·DLCF1 지문) → Core. CI `design` 잡이 exporter 왕복을 검사한다. Unity는 이와 별도로 **레거시 DesignData JSON 32개를 실행 파일 옆에서 다시 읽는다**(이름·문구·소비 아이템·Meta_Currency). 레거시 SO 426개는 런타임 미사용.

### 10.4 텍스트 데이터 공백

공식 CardDef·AllyMonsterDef·RelicDef·StatusDef·EventDef에는 설명 문구 열이 없다. RD-03 §8과 RD-07 Y07은 `Cards_Text` 문자열 키 조회를 요구한다. 그러나 레거시 `Cards_Text`는 레거시 카드 ID 기준이고 공식 카드 ID와 겹치지 않는다(레거시 98종 ∩ 공식 182종 = 0). **공식 카드·몬스터·유물의 설명을 화면에 표시할 원천이 없다** (RA3-F007).

### 10.5 카드 전략 구성 (정적)

- 스킬 87장 중 효과에 피해 연산이 있는 카드: NEC 2 · ELE 2 · BEA 3 · HOL 3 · COM 4 = **14장**.
- 피해 광역 대상은 `LockedEnemyMonsters`(보스 본체 제외, RD-04 §11.2·F33)이고, 단일 대상(`SelectedEnemy`/`PreSelectedSequence`)은 보스 본체 지정이 가능하다.
- Composite 스킬 분기의 대상: `SelectedLivingAlly` 17, Shield 14, AllyAtkAdd 9 등 **아군 몬스터를 전제로 하는 효과가 다수**다.
- 결론: 현 데이터로 순수 마법 덱은 보스 본체 타격 수단이 단일 피해 스킬 몇 장으로 제한된다. NEC는 피해 스킬 2장뿐이다. 자유 덱빌딩 C안을 실현하려면 카드 구성 재검토가 필요하다 (RA3-F012, DESIGN-GAP). 실제 승률은 MS-08 시뮬레이션·플레이로만 판단할 수 있다.

## 11. 전투 및 보스 분석

### 11.1 전장

| 항목 | Core | Unity | 판단 |
|---|---|---|---|
| 아군 슬롯 | 4 (`BattleField.cs:96`) | 4 (`BattleScreenSession.cs:192`) | KEEP. 주석 "아군 3칸·적 5칸"(`:109`)은 오래된 문구일 뿐 실제 구조는 4+4. **지시서 §6.3의 "레거시 3+5 구조 사용" 보고는 주석 기준의 오인으로 판단한다** |
| 적 슬롯 | 4 | 4 | KEEP |
| 보스 본체 | 독립 개체(`BattleField.cs:661 PlaceBoss`, `ctx.Enemies` 포함) | **스냅숏·화면에 없음** (`BattleScreenSession`·`BattleScreenView`에 Boss 참조 0) | RA-F04 |
| 플레이어 본체 | Player 상태 | HP 텍스트만. 독립 개체·대상 표시 없음 | RA3-F014 |
| 배치 | — | **아군 행 x=-470, 적 행 x=+470의 좌우 한 줄 배치** (`BattleScreenView.cs:770~779`) | 최신 A안(좌우 가로 일렬)과 같은 방향. RD-20 §5(적 위·아군 아래)와는 다름. 기존 배치 재사용 가능 |
| 최대 10캐릭터 | 4+4+보스+플레이어=10 | 현재 8칸만 표시 | 플레이어·보스 칸 추가 필요 |

### 11.2 전투 조작

| 항목 | 현재 | 공식 계약 | 판단 |
|---|---|---|---|
| 수동 개별 공격 | Core `TryAttack(attacker, target)` 존재, 테스트 10개 파일. **UI 호출 0** | RD-05 §4 (공격자, 대상) 쌍 | MODIFY: UI 연결 |
| 턴 종료 | `TurnFlow.EndPlayerTurn`이 방어 Shield(3+DEF) 지급 후 공격 명령 몬스터 전원 일괄 공격 (`TurnFlow.cs:66~81`) | F17·F23·RD-20 §7.1 폐기 | REMOVE(일괄 Resolve) |
| 공격/방어 토글 | `ToggleCommand`(`BattleScreenSession.cs:553`) | 폐기 | REMOVE |
| 일괄 공격 대상 지정 | `TrySetAttackTarget`(`:562`) | 개별 공격으로 대체 | REPLACE |
| 전체 자동 공격 | 없음 | 없음 | HOLD (UD-01) — 구현하면 개별 공격 JU를 순서대로 실행하는 입력으로만 정의 권장 |
| 공격 없이 턴 종료 | 가능(단 일괄 공격이 자동 실행됨) | 가능 | 일괄 공격 제거 후 자연 해결 |
| 입력 잠금·취소 | RD-02 계약 구현, IMP-050A 수명 수정 | — | KEEP |

### 11.3 보스

- Core: 독립 본체·하수인 4칸·패턴(5)·페이즈·B4 처형·B5 광역 구현(IMP-017·087).
- 대상: Core는 단일 대상 스킬과 개별 공격에서 보스 지정을 허용한다. 광역은 F33에 따라 본체 제외.
- Unity: 보스 HP·예고·상태·대상 선택 없음. 현재 일괄 공격은 `DefaultAllyTarget`이 일반 칸이 모두 빌 때만 보스로 떨어진다(`TurnFlow.cs:224~236`, EXEC-01 확인).
- **RA-F04 재평가**: 하수인을 모두 처치하면 일괄 공격이 보스를 칠 수 있으므로 "모든 보스전 클리어 불가"는 정적으로 확정되지 않는다. 대신 보스 정보가 없어 의사결정이 불가능하고, 소환이 이어지면 보스에 닿지 못할 수 있다. **P0 → P1로 조정**하고 MS-07 첫 화면 작업에 포함한다. 실제 진행 차단 여부는 실행 검증 대상이다.

## 12. 클래스별 분석

| 클래스 | 공식 Core (Issue) | Unity 실제 연결 | 레거시 잔존 | 자유 덱빌딩 적합성 | 판정 |
|---|---|---|---|---|---|
| NEC | 카드 기반 희생·사망 효과(#165 IMP-024A), 토큰, Poison | 단일 대상 희생만 가능(대상=희생 일치 시). **다중 희생 입력 없음**(`CardPlay.cs:308~336`, UI가 `Sacrifices` 미설정). 희생 카드 9장(스킬 6·몬스터 3) 중 다중·별도 선택형은 사용 불가 추정(LIKELY) | 독립 희생 버튼(항상 거부, `BattleScreenSession.cs:516~519`), 결과 화면 "누적 희생" | 피해 스킬 2장 → 마법형 NEC 성립 어려움 | MODIFY (#240) |
| ELE | 공식 전장/손패 융합 7레시피(#167 IMP-025A, `EleFusion.cs`), 원소 변환(#174 IMP-075) | **공식 융합·원소 선택 입력 없음.** 화면의 "융합" 버튼은 레거시 `FusionSystem`(`Fusion.cs:148~191`, 클래스 무관, 결과가 런 덱 영구 변경 `RunState.cs:1118~1124`) | 융합 충전 지급(`RunProgression.cs:333~334`), 성소 | 피해 스킬 2장(+광역) | MODIFY (#241) + 레거시 융합 REMOVE |
| BEA | 자동 진화(#168 IMP-025B, 라운드 종료 판정), 무작위 분기 90/10 | 진화 결과는 전투 상태로 반영. **진행도·조건 표시 없음** | — | 피해 스킬 3장 | KEEP(Core) + MODIFY(표시, #241). 별도 진화 화면은 불필요 |
| HOL | 회복·부활(#166 IMP-024B, 공식 `RD15_C_HOL_RK01~04`) | 세션은 공식 부활을 지원(`BattleScreenSession.cs:507~510`). **뷰는 레거시 ID `HOL_SKL_004`일 때만 부활 대상 선택창을 연다**(`BattleScreenView.cs:222`) → 공식 부활 카드 사용 경로 불명(LIKELY 사용 불가) | — | 피해 스킬 3장, 회복·보호 중심 | MODIFY (#240) |

클래스 고유 Core는 모두 재사용한다. 병목은 UI 입력·표시다. 새 기능 재개발은 필요 없다.

## 13. 자유 덱빌딩·마법·함정 분석

| 전략 | 현 데이터·규칙으로 구성 가능성 (정적) | 제약 |
|---|---|---|
| 순수 소환 | 가능 (몬스터 90장) | — |
| 순수 마법 | 제한적 | 피해 스킬 14장, 보스 광역 불가, 플레이어 공격 없음(F24), 아군 전제 스킬 다수 |
| 순수 함정 | **불가** | 함정 카드·설치 상태·발동 규칙 없음 |
| 소환·마법 혼합 | 가능 | 마법은 주로 몬스터 강화형 |
| 희생·물량·지속 피해·방어·진화·융합 | Core 가능 | UI 입력 부족(§12) |

**함정 재사용 가능 요소** (근거: `Battle/TriggerBus.cs:379`): 사건 종류 `UnitDied`, `AllySummoned`, `AllyAttacked`, `EnemyAttackHit`, `EnemySpawned`, `AllyRevived`, `AllyFused`, `AllyEvolved`, `AllyActualHealed`가 이미 있다. 카드 효과 발동 조건은 `CardPlayConfirmed`, `SacrificeSucceeded`, `OnDraw` 3종뿐이다(`OfficialCardEffects.cs:9~16`).

| 함정 구현 대안 | 장점 | 단점 | 권장 |
|---|---|---|---|
| A. 스킬 + 지연 발동 키워드(설치 상태를 전투 한정 상태로 표현) | 카드 타입 3종 유지(F105 최소 개정), TriggerBus 재사용 | 표시 영역·한도·동시 발동 순서 규칙은 새로 필요 | **권장** (기술) |
| B. 독립 Trap 카드 타입 + 설치 영역 | 기획 의도가 명확, UI 구분 쉬움 | RP-06 F105·RD-07 Y01·RD-18 스키마·저장·UI 전 계층 개정 | 기획 결정 시 |
| C. 몬스터 고유 능력(반응형)으로 대체 | 신규 구조 없음 | "함정" 전략이 소환 의존이 됨 | 비권장 |

어느 대안이든 "적 행동 직전" 사건 종류(현재 없음), 턴 종료 시점 발동, 동시 발동 순서, 저장(전투 중간 저장이 없으므로 전투 한정이면 저장 영향 없음), UI 표시 영역이 새로 필요하다. 사용자 결정 UD-02.

## 14. 전체 런 진행 구조 (실제 제품 호출 경로, 25단계)

| # | 단계 | 실제 Unity 경로 (상태 권한) | 데이터 출처 | 공식 Core 대응 | 상태 |
|---|---|---|---|---|---|
| 1 | 앱 시작 | `RunMapView.Start()` → 공식 카탈로그 + 레거시 DesignData 로드, `SaveFileStore` 생성 | 공식 JSON + 레거시 JSON | `OfficialCatalogRuntimeLoader` | 혼합 |
| 2 | 타이틀 | `RunMapView` 버튼(5층·2층·이어하기·메타 성장·설정·크레딧·종료) `:1305~` | — | — | 레거시 버튼 잔존 |
| 3 | 신규 게임 | `StartNew` → 기존 레거시 슬롯이 있으면 교체 확인(`ReplaceActiveRun`) | 레거시 슬롯 | `TryStartNew`는 기존 체크포인트가 있으면 거부(RD-19 §3) | **규칙 불일치**: 공식은 "포기·정산 후 새 런" |
| 4 | 클래스 선택 | 5층 버튼만 `ClassSelectScreenSession(_store.LoadMeta())` (`:428`), 2층 버튼은 건너뛰고 NEC (`:415~418`) | 레거시 MetaSave | 공식 프로필 v3 해금 연쇄 | 레거시 |
| 5 | 공식 런 생성 | `_official.TryStartOfficialRun(…, RunStartProfile.FromMeta(meta), tutorialEnabled)` (`:479`) | 공식 + 레거시 meta | `OfficialRunCheckpointSession.TryStartNew`(튜토리얼 false 고정) | 공식(부분) |
| 6 | 맵 초기화 | `RunSave.Capture` → `_store.SaveRun` → `Resume` → `RunSave.Restore` + `AttachOfficialCatalog` (`:490~511`) | 레거시 v2 저장 | v4 저장 | 레거시 저장 |
| 7 | 노드 선택 | `ClickNode` → `RunMapSession.CanEnter` | `run.Map`(공식 45슬롯) | `TryEnterBattle` 등 | 공식 맵 종류 |
| 8 | 노드 진입 | 종류별 분기 (`:888~920`) | — | 종류별 Try* | 혼합 |
| 9 | 전투 생성 | `RunSave.Capture(BattleEntry)` → `_map.EnterBattle()` → `RunBattle.StartOfficial` | 공식 | `TryEnterBattle` | 공식 전투 + 레거시 저장 |
| 10 | 전투 명령 | `BattleScreenSession` (소환·스킬·명령 토글·일괄 대상·턴 종료) | — | `TryAttack` 미사용 | 레거시 명령 |
| 11 | 전투 종료 | `SaveBattleOutcome` (`:1060~1071`) | 레거시 | `TryFinishBattle` | 레거시 저장 |
| 12 | 보상 | `RunMapSession.Result()` → `RewardFlow.ForBattle` → `ForOfficialBattle`; 확정은 `_store.ConfirmRewardAndPersist` → `RewardFlow.Confirm` | 공식 후보 + 간이 확정 | `BattleRewards`(승리 회복·TOP 필수) | 혼합 |
| 13 | 상점 | `_store.EnterShopAndPersist` → `ShopFlow` | **레거시 카드·유물** | `TryEnterShop/Buy/Refresh/RemoveShopCard/Leave` | 레거시 |
| 14 | 이벤트 | `EventFlow.Enter` (`:895`) | **레거시 이벤트·카드·강화** | `TryEnterEvent/SelectEvent/ConfirmEventLethal/Cancel` + 특수 전투 | 레거시 |
| 15 | 휴식 | `RestScreenSession` (공식 판정 `_run.Map != null`, 회복만) | 공식 회복 | `TryEnterRest/RestHeal/RestAcquireBuff/RestPurifyFloorDebuff` | 부분 |
| 16 | 저장 | `SaveFileStore`(`save_slot_0.json`) | 레거시 v2 | v4 `official_run_v4.json` | 레거시 |
| 17 | 이어하기 | `Resume(save)` → `RunSavePhase`별 분기 | 레거시 | `TryResume` | 레거시 |
| 18 | 층 이동 | `RunProgression.TryCompleteNode` (레거시 저장 계층에서 카탈로그 없이 복원된 런으로 실행) | 혼합 | `TryCompleteNode` | 혼합(RA3-F002) |
| 19 | 보스전 | 9와 같음. 보스 본체 비표시 | 공식 | 동일 | RA-F04 |
| 20 | 최종 승리 | 노드 완료 → `Settlement(run)` | — | 정산 대상 SettlementPending | 레거시 정산 |
| 21 | 패배 | `BattleOutcomePersistence` → 결과 | — | 동일 | 레거시 저장 |
| 22 | 포기 | 일시정지 → 포기 → 레거시 정산 | — | `TryForfeit` | 레거시 |
| 23 | 결과 정산 | `_store.CreateSettlement` → `MetaProgression.CreateSettlement`(영혼·인장) / 2층 런은 Meta_Currency (`:1074~1091`) | 레거시 | `RunSettlement` + F99 영수증 | 레거시 |
| 24 | 프로필 반영 | `meta.json` | 레거시 | `OfficialProfilePersistence`(v3) — 런타임 참조 0 | 레거시 |
| 25 | 신규 런 재시작 | 타이틀 → 3 | — | — | 레거시 |

## 15. 공식 런 상태기계 통합 집중 분석

> **[EXEC-04 보완]** 권한 15개 표, 10개 기준 A/B/C 비교, RA3-W01 책임 재정리, 저장 계약, 검증 책임 15개는 §43 참조. 병행 권장(§15.5·§15.6)은 §47.1에서 순차로 정정.

### 15.1 현재 실제 구조

- 런 진행 권한이 세 곳에 나뉘어 있다: ① `RunMapView`(화면 전환·저장 시점·분기), ② `SaveFileStore`(레거시 저장·정산·성소·상점·소비 아이템 변경을 "복원→변경→교체" 방식으로 직접 수행), ③ `RunState`·`RunProgression`(노드 완료·층 이동).
- "공식 런인지" 판정이 객체마다 다르다: `RunMap.KindOf`는 `run.OfficialCatalog != null && run.Map != null`(`RunState.cs:768`), `RewardFlow.ForBattle`은 `run.OfficialCatalog != null`(`Rewards.cs:164`), `RestScreenSession`은 `_run.Map != null`(`RestScreenSession.cs:109`), 공식 흐름은 세션 존재 여부(`IsOfficialEventNode` 등). 그런데 **`SaveFileStore`와 `RunSave.Restore`는 공식 카탈로그를 붙이지 않는다**(`SaveFileStore.cs`·`RunSave.cs`에 `AttachOfficialCatalog` 0건). 그래서 저장 계층에서 실행되는 변경(보상 확정·노드 완료·상점·휴식·이벤트 완료)은 레거시 규칙 분기로 판정될 수 있다 (RA3-F002, 근거 CONFIRMED-STATIC, 영향 LIKELY).

### 15.2 공식 상태기계 실제 지원 범위

`Core/Save/OfficialRunCheckpoint.cs:318~805` `OfficialRunCheckpointSession` 공개 API 26개(정적 `TryStartNew`·`TryResume` 포함)와 저장소 `OfficialRunCheckpointStore`의 `TryLoad`·`TryReplace`:

| 영역 | 지원 API | 테스트 | 미지원·빈틈 |
|---|---|---|---|
| 생성·이어하기 | `TryStartNew`(기존 체크포인트 있으면 거부), `TryResume`(정산 대기 분리), 저장소 `TryLoad`·`TryReplace` | `Imp047CheckpointSaveResumeTests` | 튜토리얼 플래그 false 고정(`:396`). 클래스 해금 검증은 `RunStartProfile` 입력에 의존 |
| 전투 | `TryEnterBattle`, `TryFinishBattle`, `TryReturnToCheckpoint`, `TryForfeit` | 있음 | 전투 내부 입력은 범위 밖(BattleContext) |
| 보상 | `TryGetRevealedReward`, `TryConfirmReward(cardIndex)` | 있음 | — |
| 노드·층 | `TryCompleteNode` | 있음 | 선형 맵 전제 |
| 상점 | `TryEnterShop`, `TryBuyShopOffer`, `TryRefreshShop`, `TryRemoveShopCard(…confirmLethalRemoval)`, `TryLeaveShop` | 있음 | — |
| 휴식 | `TryEnterRest`, `TryRestHeal`, `TryRestAcquireBuff`, `TryRestPurifyFloorDebuff` | 있음 | — |
| 이벤트 | `TryEnterEvent`, `TrySelectEvent`, `TryConfirmEventLethal`, `TryCancelEvent`, 특수 전투 `TryEnter/FinishSpecialEventBattle` | 있음 | — |
| 저장 실패 | `RetrySave`, `IsSaveBlocked` | `Imp049BSaveFailureRecoveryTests` | — |
| 정산 | 런 종료 시 SettlementPending 저장. 프로필 반영은 `OfficialProfilePersistence`(IMP-048)가 `TryFinalizeSettledRun` 호출 | `Imp048ProfileSettlementRecoveryTests` | 세션과 프로필 정산을 묶는 상위 조정자 없음 |
| 지문 | DLCF1 검증, 불일치 거부 | `Imp049AContentFingerprintTests` | — |

이 API를 쓰는 테스트는 EditMode 5개 파일뿐이고, Unity 런타임 호출은 0건이다. **"공식 런 상태기계는 Core에서 기능적으로 완성, 제품 미연결"로 판단한다** (CONFIRMED-STATIC).

### 15.3 상태 권한 (현재 → 권장)

| 상태 | 현재 권한 | 권장 권한 |
|---|---|---|
| 런 상태·HP·Gold·덱·유물 | `RunState` (RunMapView·SaveFileStore·레거시 Flow가 각각 변경) | `OfficialRunCheckpointSession`만 변경, Unity는 조회 |
| 층·노드·방문 | `RunState` + `RunMapSession` | 세션 (`TryCompleteNode`) |
| 전투 상태 | `BattleContext` (BattleScreenSession 경유) | 유지 (전투 중간 저장 없음) |
| 이벤트·상점·휴식 상태 | 레거시 Flow + 레거시 Pending DTO | 공식 Flow 세션 DTO (v4 포함) |
| 난수 | `RunState` RNG + `RunSave`(일부) | v4 `RngStateSnapshot` |
| 층 디버프·노드 버프·통계 | `RunPersistentEffects` (레거시 저장에 미포함) | v4 |
| 보상 | `RewardFlow`(레거시 확정) | `BattleRewards` (세션) |
| 저장 | `SaveFileStore` | `OfficialRunCheckpointStore` |
| 프로필·해금·정산 | `MetaSave`·`MetaProgression` | `OfficialProfileSave` v3 + `OfficialProfilePersistence` + `RunSettlement` |

### 15.4 통합 대안 비교

| 기준 | A. 기존 RunMapView 유지 + 개별 연결 | B. 상태기계 중심 일괄 전환 | C. 상태기계 중심 단계적 전환 |
|---|---|---|---|
| 공식 설계 적합성 | 낮음 (권한 분산 유지) | 높음 | 높음 |
| 코드 재사용 | 화면 높음 / 레거시 Flow 계속 사용 | Core 공식 전부 재사용, 화면은 바인딩 교체 | B와 같음 |
| 상태 권한 일관성 | 낮음 (RA3-F002 지속) | 높음 | 전환 중 일시 혼재 |
| 저장 호환 | 레거시 v2 유지 → v4로 옮기려면 결국 전환 필요 | v4/v3로 일괄 전환, 레거시 파일 보존(RD-19 §10) | B와 같음(첫 단계에서 저장 경계 전환) |
| RA-F01~03 해결 | 화면별로 따로 | 한 번에 | 단계별 |
| 구현 위험 | 낮아 보이나 누적 위험 큼 | 큰 PR 하나, 회귀 위험 큼 | 중간 |
| 회귀 검증 | 화면마다 레거시·공식 혼합 경로 검증 | 전체 스모크 한 번 | 단계마다 스모크 |
| 랜덤 맵 적합성 | 낮음 | 높음 (세션 한 곳만 바꾸면 됨) | 높음 |
| 유지보수성 | 낮음 | 높음 | 높음 |

**권장: C안** (CONFIRMED-STATIC 근거 + 기술 판단). 단, 저장 경계는 부분 전환하지 않는다. 혼용 중에 레거시 v2와 공식 v4를 동시에 쓰면 이어하기 권한이 둘이 되기 때문이다. 아래 순서대로 한다.

### 15.5 권장 통합 순서

1. **선행(신규 작업 후보 RA3-W01, MS-07 첫 작업)**: Unity 런 지휘부를 세션 구동형으로 교체한다. 범위는 `TryStartNew`/`TryResume` 진입, v4/v3 저장 경계, 맵·노드 진입, 전투 진입·종료·보상 확정, `RetrySave` 오류 화면, 정산 조정자(세션 SettlementPending → `OfficialProfilePersistence`)까지다. 상점·이벤트·휴식 화면은 이 단계에서 **진입을 공식 세션으로 돌리되 기존 화면 껍데기를 재사용**한다. 레거시 Flow 호출은 이 단계에서 제품 경로에서 끊는다(코드 삭제는 나중).
   - Core 선행 수정: 튜토리얼 플래그 전달(`TryStartNew`), 정산 조정자 API(필요 시), 공식 판정 술어 단일화.
2. 화면별 공식 입력 연결: #243(보상·상점) → #244(이벤트·휴식) → #245(결과·프로필·해금) → #236(클래스 선택). 이 넷은 1번 완료 후 병렬 가능(최대 동시 2 규칙 준수).
3. 전투 화면: #237·#238·#239·#240·#241 + 공격 모델 정리(RA3-W02). 1번과 독립적이라 병렬 가능하다(전투 내부 상태는 저장하지 않음).
4. 레거시 제품 경로 코드 삭제(RA3-W03 1단계): 1~3 완료 후, 공식 경로 스모크(RA3-W08)가 통과한 뒤.
5. 최종: #247 기능 통합 → #248 기능 가독성.

- 재사용 Core: `OfficialRunCheckpointSession`, 공식 Flow 4종, `BattleRewards`, `RunSettlement`, `OfficialProfilePersistence`, v4/v3, 지문.
- 재사용 Unity: `BattleScreenView` 좌우 배치·손패·입력 잠금, 각 노드 화면의 레이아웃 껍데기, IMP-050A 바인딩·프리팹, 오류 패널.
- #233 완료 이력은 유지한다(바인딩 기반은 그대로 쓰임).

### 15.6 지시서 §12.5 질문에 대한 답

| # | 질문 | 답 |
|---|---|---|
| 1 | 통합이 필요한가 | 필요하다. ✖ 25건 중 22건이 같은 원인(§6.3) |
| 2 | 상태기계를 그대로 쓸 수 있는가 | 대부분 그대로. 튜토리얼·정산 조정·판정 술어만 보완 |
| 3 | 선행 Core 수정 | 소규모 필요(위 1번) |
| 4 | 기존 Issue 수정으로 해결되는가 | 화면별 연결은 #243·#244·#245·#246 범위 수정으로 가능. **지휘부 교체는 어느 Issue에도 온전히 없다** → #246 IMP-057B 범위 확대 또는 신규 선행 작업 1개 |
| 5 | 별도 선행 작업 | 권장(RA3-W01). #246을 확대하는 방식도 가능(UD-09로 PM 결정) |
| 6 | #233 이력 유지 | 유지 |
| 7 | 화면 재사용 | 레이아웃·입력 잠금·바인딩은 재사용, 상태 호출부는 교체 |
| 8 | RA-F01~03 동일 원인 해결 | RA-F01·F02·F03 모두 R1으로 해결. RA-F04는 별도(전투 UI) |
| 9 | 통합과 저장 연결을 하나로 | 하나로 묶어야 한다(저장 권한 이중화 방지) |
| 10 | MS-07 첫 작업인가 | 런 흐름 화면(#236·#242~#246)에 대해서는 첫 작업. 전투 화면(#237~#241)은 병렬 가능 |
| 11 | 영향받는 후속 작업 | #236, #242, #243, #244, #245, #246, #247, #248, #249, #260, #261 |
| 12 | 랜덤 맵 시 추가 변경 | 있다. v4 맵 DTO가 `MidRestPositions` 기반 선형 표현이고 노드 주소가 (층,위치)다 → 저장 v5·맵 그래프 모델 필요(RA3-F018). 통합 때 노드 식별을 위치 비의존 ID로 해 두면 MS-09 변경 범위가 줄어든다 |

### 15.7 영향 매트릭스

| 기능 | 현재 권한 | 공식 Core 지원 | Unity 연결 | 권장 권한 | 변경 대상 | 기존 Issue | 선행 조건 |
|---|---|---|---|---|---|---|---|
| 신규 런 | RunMapView+SaveFileStore | `TryStartNew` | ✖ | 세션 | RunMapView 시작부, 교체 확인 → 포기 정산 흐름 | #236·#246 | RA3-W01 |
| 클래스 선택·해금 | MetaSave | 공식 프로필 v3 | ✖ | 프로필 저장소 | ClassSelectScreenSession | #236 | RA3-W01 |
| 맵·노드 진입 | RunMapSession | 세션 Try* | △ | 세션 | ClickNode | #242 | RA3-W01 |
| 전투 진입·종료 | RunMapView+SaveFileStore | `TryEnterBattle/FinishBattle` | △ | 세션 | ShowBattle·SaveBattleOutcome | #246·#247 | RA3-W01 |
| 전투 내부 | BattleContext | 동일 | △ | 동일 | BattleScreenSession/View | #237~#241 | 없음(병렬) |
| 보상 | RewardFlow | `BattleRewards` | △ | 세션 | 보상 화면 | #243 | RA3-W01 |
| 상점 | ShopFlow | `OfficialShopFlow` | ✖ | 세션 | ShopScreenSession/View | #243 | RA3-W01 |
| 이벤트 | EventFlow | `OfficialEventFlow`+특수 전투 | ✖ | 세션 | EventScreenSession/View | #244 | RA3-W01 |
| 휴식 | RestScreenSession | `OfficialRestFlow` | △ | 세션 | RestScreenSession/View | #244 | RA3-W01 |
| 층 이동 | RunProgression | `TryCompleteNode` | △ | 세션 | — | #242 | RA3-W01 |
| 저장·이어하기 | SaveFileStore v2 | v4 | ✖ | 세션 저장소 | 타이틀 이어하기, 오류 화면 | #246 | RA3-W01 |
| 포기 | RunMapView | `TryForfeit` | ✖ | 세션 | 일시정지 메뉴 | #246 | RA3-W01 |
| 정산·결과 | MetaProgression | `RunSettlement`+`OfficialProfilePersistence` | ✖ | 프로필 저장소 | 결과 화면 | #245·#246 | RA3-W01 |
| 레거시 저장 파일 | SaveFileStore | 보존·비변환(RD-19 §10) | — | 읽지 않음, 존재 안내만 | 타이틀 | #246 | UD-07 |

## 16. 런 경제 및 메타 분석

- 공식 경제(RD-12): 확정 전투 골드 400G, 상점 3/1/1(35/60/25G), 제거 30G 방문 1회, 승리 회복, TOP 필수 3택1. Core `BattleRewards`·`OfficialShopFlow`에 구현.
- 제품 경로 차이: 승리 회복 없음, TOP 건너뛰기 허용(`RewardFlow.Confirm`이 `cardIndex` null 허용), 상점은 레거시 가격·진열, 공식 카드 제거 불가 (RA3-F003, RA-F02).
- 메타: 공식은 클래스 해금 연쇄 NEC→ELE→BEA→HOL, NEU 달성 표시, 도전과제 2종, F99 결과 영수증, 메타 재화 없음. 제품은 영혼·인장·언락 구매·레거시 업적 수치 (RA3-F008, RA3-F010).
- 무한 경제·중복 보상: 공식 경로는 완료 키·후보 고정으로 막는다(RD-19 §5). 레거시 경로의 중복 방지는 `SaveFileStore` 교체 비교로만 보장된다. 정적으로 결함은 찾지 못했다.
- 도감·통계 화면: 통계 DTO는 v4에 있으나 화면 없음. MVP 포함 여부 HOLD(UD-06).

## 17. 저장·복원·정산 분석

| 항목 | 공식 계약(RD-19) | Core 공식 | Unity 제품 | 판단 |
|---|---|---|---|---|
| 런 파일 | `official_run_v4.json` + 지문 | 구현 | `save_slot_0.json`(v2) | RA-F03 |
| 프로필 | `official_profile_v3.json` | 구현 | `meta.json` | RA3-F010 |
| 지속 효과·통계·RNG·ID 레지스트리 | 반드시 저장 | v4 DTO 보유 | v2에 없음 | RA-F03 (데이터 유실 LIKELY) |
| 맵 | "45칸 고유 ID·유형·후속" | v4는 `MidRestPositions`+방문 목록(규칙으로 재구성) | v2 시드 재생성 | 현재는 동등하나 분기 맵에서 부족 (RA3-F018) |
| 정산 1회 보장 | SAVE-P2 5단계 | 구현(IMP-048) | 레거시 SettlementPending | 연결 필요 |
| 저장 실패 | SAVE-P3 | `RetrySave` | 레거시 진단 코드 | 연결 필요 |
| 레거시 파일 | 지우지 않음·읽지 않음·변환 없음 (RD-19 §10, A-04) | — | 현재는 레거시를 주 저장으로 사용 | **정책은 이미 확정되어 있다.** 전환 후 레거시 파일 처리(안내 문구 여부)만 UX 결정 |
| 새 런 덮어쓰기 | 진행 중 런은 포기 확정 전 새 런 불가 | `TryStartNew` 거부 | 교체 확인 대화상자로 덮어씀 | 전환 시 UX 변경 |
| 저장 경로 | `persistentDataPath` | — | `companyName DefaultCompany` 기반 | 출시 전 회사명 확정 필요 (RA3-F026) |

## 18. 사용자 경험 분석 (이미지 없는 MS-07 기준)

| 영역 | 현재 | MS-07 필수 여부 | 권장 |
|---|---|---|---|
| 플레이어 본체·보스 본체 표시 | 없음 | 필수 | 좌우 일렬 양 끝에 독립 칸(텍스트·도형) |
| 카드 설명·키워드 설명 | 레거시 문구만(공식 카드는 공백 추정) | 필수 | 공식 텍스트 표(RA3-W04) |
| 유효 대상 강조·사용 불가 사유 | 세션에 거부 코드 있음, 표시 범위 미확인 | 필수 | RD-02 §5 거부 분류를 문구로 표시 |
| 예상 피해 | 없음(확인 못 함) | 편의 | MS-08 피드백 후 결정 |
| 상태이상 정보 | 슬롯 표시 있음 | 필수 | 공식 상태 8종 문구 |
| 행동 예고 | 일반 적만 | 필수 | 보스 포함 |
| 전투 기록(로그) | 없음 | **필수(이미지 없는 검증용)** | Core 사건 목록을 텍스트 로그로 (#249 분할의 MS-07분) |
| 덱·버림·소멸 조회 | 전투 중 있음 | 필수 | 맵에서 런 덱 조회 추가 |
| 진화 진행도·융합 가능 표시 | 없음 | 필수(클래스 차별화) | #241 |
| 설정 | 화면만 | 오디오는 MS-11, 속도는 MS-10, 접근성은 MS-12 | 범위 분리 |
| 튜토리얼 | NEC 1노드 | 선택 | MS-12 또는 출시 후(UD-06) |
| 도감·통계 | 없음 | 선택 | HOLD(UD-06) |
| 오류 안내 | 레거시 저장 진단 | 필수 | SAVE-P3 재시도 화면 |
| 해상도 | 1920×1080 기준 스케일러 | 필수(기능 가독성) | #248 분할 |

## 19. 레거시 제거 및 재사용

| 대상 | 실제 사용 경로 | 공유 의존 | 저장 호환 영향 | 삭제 전 선행 | 대체 기능 | 권장 시점 | 사용자 승인 |
|---|---|---|---|---|---|---|---|
| 2층 모드 (`RunMode.TwoFloors`, `Stage1Build`, 타이틀 버튼, Meta_Currency 정산, `RunFlow.NewRun` 기본값) | 타이틀 버튼(실제로는 NEC 5층), 레거시 테스트 | RunState·RunSave·MetaProgression·테스트 다수 | v1 레거시 파일(보존·비변환이므로 영향 없음) | RA3-W01 | 공식 5층 | 버튼 MS-07 초, 코드 MS-07 말(RA3-W03) | 확정 방향(재질문 불필요) |
| 공격/방어 명령·일괄 Resolve (`TurnFlow.cs:12,66~81`, `ToggleCommand`, `TrySetAttackTarget`, `BatchAttackTarget`) | 제품 전투 전체 | 튜토리얼 5단계, 전투 테스트 다수 | 없음(전투 중간 저장 없음) | 개별 공격 UI 연결 | `TryAttack` (+자동 공격 결정 시) | MS-07 | UD-01만 |
| 독립 희생 버튼 (`TrySacrifice`=false) | 화면 버튼 | 튜토리얼 문구 | 없음 | 다중 희생 UI | 카드 기반 희생 | MS-07 | 불필요 |
| 레거시 융합·융합 충전·성소 (`Fusion.cs FusionSystem`, `RunProgression.cs:333`, `SanctuaryFlow`, `FusionCharge`·`FreeFusion*` 필드) | 전투 융합 버튼, 맵 바, 성소 화면(공식 맵에선 미도달) | RunState 정산 루프, RunSave 필드 | 레거시 파일 필드(보존) | ELE 공식 융합 UI | `EleFusion` | 제품 경로 차단 MS-07 / 코드 삭제 MS-07 말 | 불필요(MVP 제외 확정) |
| 카드 강화 (`Events.cs:87,389~391`, `RestFlow` 강화, `Cards_Upgrade`, `RunCard.Upgraded`) | 레거시 이벤트(공식 런에서 실행됨) | RunSave 필드 | 레거시 필드(보존) | RA3-W01 | 없음 | MS-07 | 불필요(F57) |
| 레거시 이벤트·상점·휴식 Flow | 공식 런의 이벤트·상점 | SaveFileStore·화면 세션 | 레거시 Pending DTO | RA3-W01 | 공식 Flow | 경로 차단 MS-07 초, 코드 삭제 MS-07 말 | 불필요 |
| 레거시 저장(`SaveFileStore`·`RunSave`·`MetaSave`·`MetaProgression`) | 제품 저장 전부 | 테스트 다수 | 사용자 레거시 파일은 **삭제·변환 금지**(RD-19 §10) | RA3-W01 | v4/v3 | 코드는 MS-12까지 보존 권장(레거시 파일 감지 안내에 일부 필요할 수 있음) | 파일 처리 UX만 |
| 메타 성장·영혼·인장·언락 구매 (`MetaGrowthScreenSession`, `ClassSelectScreenSession` 메타 부분, `Meta_*` JSON) | 타이틀·클래스 선택·결과 | `meta.json` | 레거시 파일 보존 | RA3-W01 | 공식 프로필 v3 | MS-07 | 불필요(F91) |
| 소비 아이템 (`ConsumableFlow`, 맵 칸) | 맵 바(공식 런에서는 비어 있음) | 상점 세션·PlayMode 테스트 | 레거시 필드 | — | 없음 | MS-07 | 불필요(F83) |
| 레거시 DesignData JSON 32개 | 이름·문구·소비 아이템·Meta_Currency 조회, 시뮬레이터, 테스트 | 시뮬레이터, EditMode 77개 파일 | 없음 | 공식 텍스트 표(RA3-W04), 시뮬레이터 이전(RA3-W06) | 공식 카탈로그 | MS-08 말~MS-12 | 불필요 |
| 생성 ScriptableObject 426개 + 임포터 9개 | 런타임 미사용 | Editor 임포터·테스트 | 없음 | RD-00 §8 **A-05 게이트(SO 처리)** | 없음 | MS-12 | **필요(A-05)** |
| 레거시 PlayMode 테스트(상점·성소·소비 아이템 등) | 폐기 기능 검증 | — | — | RA3-W08 공식 스모크 | 공식 경로 PlayMode | MS-07 말 | 불필요(교체) |
| 레거시 `docs/design` 00~45 | CI `check_design.py`가 정본 기대값으로 검사 | `build_ops/master_xlsx`, game-design 스킬, CLAUDE.md | — | 정본 정리(RA3-W05) | RP/RD | REVISION-DESIGN-01 | **필요(삭제 아닌 대체 표기)** |
| 미사용 씬·프리팹 | 발견 못 함(씬 1, 프리팹 2 모두 사용) | — | — | — | — | — | — |

삭제 대상이 아닌 것: 사용자 저장 파일·프로필·해금 정보, Git·PR·승인·QA 이력, 보존 태그 4개(IP-01), 기존 미커밋 작업.

## 20. 테스트·CI·검증 구조

> **[EXEC-04 보완]** `check_design.py` R17이 공식 카탈로그 게이트·Excel 일치를 검사한다. 이 절의 해당 서술 정정은 §42.3·§53.2 #7 참조.

| 대상 | 실제 | 제품 경로 검증 여부 |
|---|---|---|
| Core NUnit (`tools/dotnet/DarkLegion.Core.Tests`) | CI `core` 잡이 Core + EditMode 테스트 소스를 컴파일해 실행, `LegacyBotRegression` 제외 | Core만 |
| Unity EditMode | `Tests/EditMode` 136개 + `Scripts/Editor/Tests` 5개. 공식 데이터 참조 67개, 레거시 참조 77개(중복 포함, EXEC-01 집계) | Core·세션 단위 |
| Unity PlayMode | 8개 파일: `BattleDragSummon`, `BattleScreen`, `EventScreen`, `FiveFloorRun`, `Imp050aBinding`, `RestScreen`, `RunMap`, `ShopShrineConsumable`. 공식 카탈로그 참조 0, 레거시 런으로 시작 | **레거시 경로만** |
| Unity CI | 없음 (PlayMode·EditMode Unity 실행은 수동) | — |
| 설계 검사 CI (`design` 잡, 필수) | `check_design.py`는 기본 경로 `docs/design`, "정본 기대값 (01 §7)"으로 레거시 수치 검사(예: 보스 HP 47/59/73/87/101). 공식 데이터의 보스 HP는 28/32/36/42/50 | **레거시 설계를 필수 검사로 강제** (RA3-F017) |
| 구현 계획 검사 | `check_implementation_plan.py` | 계획 데이터 형식 |
| 시뮬레이터 | `tools/dotnet/DarkLegion.Sim/RunSimulator.cs:39 DesignDataFiles.Load()` — 레거시 데이터만 | 공식 게임 아님 (RA3-F020) |
| 공식 상태기계 테스트 | EditMode 5개 파일 | 제품 화면 미포함 |

검증 공백 (지시서 §19.2 질문):
1. 공식 Core 테스트는 Unity 제품 경로를 검증하지 않는다.
2. 공식 저장 테스트는 실제 이어하기(레거시 슬롯)를 검증하지 않는다.
3. 공식 상점·이벤트 테스트는 화면 연결을 검증하지 않는다.
4. 보스 테스트는 UI 대상 선택을 검증하지 않는다(UI 대상 자체가 없음).
5. 클래스 테스트는 사용자 조작을 검증하지 않는다(다중 선택 UI 없음).
6. 완료 판정의 과대 해석: IMP-031·032A/B·033A·034A·047·048의 "완료"는 Core 범위로는 타당하지만, 제품에서 그 기능을 쓸 수 있다는 뜻으로 읽히면 과대 해석이다.
7. 레거시 PlayMode 테스트가 공식 제품 요구사항을 대신 검증하는 것처럼 보일 수 있다(`FiveFloorRunPlayModeTests`도 레거시 런 시작 경로).
8. 전체 런 자동화(IMP-066 미착수)는 제품 경로를 아직 포함하지 않는다.
9. 마법·함정·혼합 전략 검증 수단 없음(봇 정책은 IMP-061A~C 미착수, 함정 미정의).
10. 랜덤 맵 검증 구조 없음.
11. 교체 대상: PlayMode 8개 중 공식 경로로 바꿀 것(전투·맵·이벤트·휴식·상점), 삭제할 것(`ShopShrineConsumable`의 성소·소비 아이템 부분).

기존 필수 CI(`design`·`core`)는 유지한다. 단 `design` 잡의 검사 대상(레거시 정본)은 정본 정리 결정(UD-07)과 함께 재검토해야 한다.

## 21. 기존 QA 및 HOLD (원문 확인 시도 결과)

| 항목 | 검색 경로 | 결과 | 상태 처리 |
|---|---|---|---|
| G01~G07 | 저장소 전체 grep, Issue/PR 본문 386건 | 정의 원문 **없음**. PR 본문(#304·#305·#308·#354·#358·#362·#366·#369·#376·#386)에 결과만 기록 | CONTRACT UNAVAILABLE. 기존 결과 유지 |
| EXT-01~27 | 동일 | 원문 없음. #384·#386 본문에 "미실행" 기록 | CONTRACT UNAVAILABLE. NOT RUN/DEFERRED 유지 |
| AUDIT-05 | 동일 | 원문 없음. #365 "AUDIT-05 미착수", #384·#385·#386 "HOLD 유지" | CONTRACT UNAVAILABLE. HOLD 유지 |
| M10 | 동일 | #384 본문: "FAIL — EXPOSURE INCREASE CONFIRMED / PR-SPECIFIC EXCEPTION ACCEPTED", 결함 도달 노드 1→최대 6 | FAIL 유지 |
| #383 FIX-QA-07 | Issue·댓글 | Open. PR #384 병합(범위 한정), Player 재검증·G03·G04 미완 | Open 유지 |
| #131 DESIGN-UI-01 | Issue·work-items | Open, UI-REV01~12(상하 대치형·곡선 슬롯·3/4 카메라·픽셀 아트…). 외부 차단 25건 | HOLD 유지. 분할 제안(§26) |
| Ready Check | `pending-ready-checks.json` | 142행 모두 PENDING(등록 시점 스냅숏) | 실시간 상태는 Projects. 변경 없음 |
| 기존 MS-07 HOLD | #384·#386 본문 | #233만 해제·완료 | 유지 |

이번 실행에서 QA 결과를 바꾸지 않았다. 이벤트 레거시 혼입 실측 기록(EVT_WANDER_MERCHANT, NEC_MON_001/002)은 지시서 §8.1의 PM 기록을 근거로 연결했고, 원 QA 로그는 이 환경에서 보지 못했다.

## 22. 전체 발견 사항

> **[EXEC-04 보완]** 신규 발견 RA3-F039~F041과 기존 발견 보정(RA3-F019 문구 철회 등)은 §44 참조. 기존 ID는 그대로다.

근거 수준: CONFIRMED-STATIC(코드·데이터·문서로 확인) / LIKELY(정적 근거 있음, 실행 확인 필요) / DESIGN-GAP / PROPOSAL / UNVERIFIED. 이번 실행에서 직접 재현한 결함은 없다. 기존 QA 증거는 별도로 표시했다.

### 22.1 RA-F01~04 재평가

**RA-F01 — 공식 런 이벤트가 레거시 EventFlow를 사용 (P0 유지)**
- 상태: 경로 CONFIRMED-STATIC / 다음 전투 예외는 기존 QA 증거(M10, #383 기록: EVT_WANDER_MERCHANT에서 NEC_MON_001/002 혼입)
- 공식 근거: RP-06 F57·F73·F82, RD-12 §7, RD-19 §10
- 호출 경로: `UI/RunMapView.cs:895` `EventFlow.Enter(_map.Run, _loaded)` → `Core/Run/Events.cs:215` `CardPool.Candidates(data.Cards, …)`(레거시 카드) / `:87,389~391` 카드 강화 / `:400` `run.AddCard` → 다음 전투 `Core/Run/RunState.cs:1021` `card definition not found` 예외
- 데이터: 레거시 Cards_Master 98종 ∩ 공식 CardDef 182종 = 0. 레거시 유물 20종 ∩ 공식 12종 = 0. 저주 CUR_001~005만 겹침
- 영향: 진행 불가. 저장 후에는 이어하기도 같은 예외(복구 불가 가능성)
- 근본 원인: R1(§23)
- Issue: #244(공식 이벤트 Unity 연결 조항 없음), #383, M10
- 6판정: 레거시 EventFlow REMOVE(제품 경로) / OfficialEventFlow KEEP
- 권장: RA3-W01에서 이벤트 진입을 `TryEnterEvent`로 전환, #244 범위에 공식 연결 조항 추가 / MS-07 / 실행 검증 필요

**RA-F02 — 공식 런 상점이 레거시 ShopFlow를 사용 (P0 유지)**
- 상태: CONFIRMED-STATIC. 구매 후 예외는 RA-F01과 같은 경로(LIKELY). 기존 G02 상점 GUI 검증 실패·차단, G03·G04 미실행
- 근거: RP-06 F79~F81, RD-12 §6
- 호출 경로: `RunMapView.cs:910` `_store.EnterShopAndPersist` → `Core/Run/ShopFlow.cs:96~99` `DrawCards`·`PickRelic`(레거시) / `:142` `data.Cards.Get(공식 ID)`=null → 공식 카드 제거 불가
- 영향: 진행 불가 가능, 덱 압축 불가, 공식 가격·진열 미적용
- Issue: #243(AR-01로 공식 연결 책임 명시됨)
- 6판정: ShopFlow REMOVE(제품 경로) / OfficialShopFlow KEEP / MS-07 / 실행 검증 필요

**RA-F03 — 제품 저장이 공식 v4/v3가 아닌 레거시 v2 (P0 유지, 근거 LIKELY)**
- 상태: 미연결 CONFIRMED-STATIC / 이어하기 시 지속 효과 소실은 LIKELY
- 근거: RP-06 F97, RD-19 §4·§6·§10
- 경로: `RunMapView.cs:623` `new SaveFileStore(...)`, `Core/Save/RunSave.cs`(노드 버프·층 디버프·통계·RNG 용도별 상태·ID 레지스트리·지문 없음). 공식 `OfficialRunSave.cs`·`OfficialProfileSave.cs` Unity 참조 0
- 영향: 이어하기 후 지속 효과·통계 손실, 데이터 변경 감지 불가, 공식 정산 1회 보장 미적용
- Issue: #246(AR-01 명시)
- 6판정: 저장 경계 REPLACE / MS-07(RA3-W01과 하나로) / 실행 검증 필요

**RA-F04 — 독립 보스 본체가 화면·스냅숏에 없음 (P0 → P1 조정)**
- 상태: 비표시 CONFIRMED-STATIC / 진행 차단은 UNVERIFIED (하수인을 모두 처치하면 일괄 공격이 보스를 친다: `TurnFlow.cs:224~236`)
- 근거: RP-06 F10~F16·F31, RD-04 §9·§11, RD-20 §5
- 경로: `Core/UI/BattleScreenSession.cs:192~193`(Allies/Enemies만), `UI/BattleScreenView.cs`(Boss 참조 0). Core는 `BattleField.cs:661 PlaceBoss`
- 기존 QA: 실제 Player에서 보스 본체 미표시 기록(지시서 §8.3)
- 영향: 보스 HP·예고·상태를 모른 채 전투, 보스 대상 마법·개별 공격 불가
- 조정 사유: 진행 차단이 정적으로 확정되지 않아 P1로 내린다. 단 MS-07 전투 화면의 첫 항목으로 둔다
- Issue: #237·#238·#239 / 6판정: 전장 UI MODIFY / MS-07

### 22.2 EXEC-03 신규 발견 (RA3-F001~)

| ID | 제목 | 상태 | P | 핵심 근거 (파일:줄) | 사용자 영향 | 근본 원인 | 관련 Issue | 6판정 | 권장 / MS | 실행 검증 |
|---|---|---|---|---|---|---|---|---|---|---|
| RA3-F001 | Unity 런 지휘부가 공식 런 상태기계를 쓰지 않음 (이중 오케스트레이션) | CONFIRMED-STATIC | P1 | `Core/Save/OfficialRunCheckpoint.cs:318~805` Unity 참조 0, `UI/RunMapView.cs` 전체 | RA-F01~03 및 F○ 위반 22건의 공통 원인 | R1 | #243·#244·#245·#246·#247 | REPLACE(지휘부) | RA3-W01 / MS-07 첫 작업 | 필요 |
| RA3-F002 | 공식 런 판정 기준이 객체마다 다르고, 저장 계층 복원은 공식 카탈로그를 붙이지 않음 | CONFIRMED-STATIC(코드) / 영향 LIKELY | P1 | `RunState.cs:768`, `Rewards.cs:164`, `RestScreenSession.cs:109`, `SaveFileStore.cs`·`RunSave.cs`의 `AttachOfficialCatalog` 0건 | 같은 런이 단계마다 레거시·공식 규칙으로 번갈아 판정될 수 있음(FIX-QA-07 계열 결함의 재발 위험) | R1 | #383·#246 | REPLACE | RA3-W01에서 판정 술어 단일화 / MS-07 | 필요 |
| RA3-F003 | 제품 보상 경로에 승리 회복 없음, 3층 TOP 건너뛰기 허용 | CONFIRMED-STATIC | P1 | `Core/Run/Rewards.cs:180~216, 223~265`; 공식 `BattleRewards.cs:42 SkipNotAllowedForTop`, `:126 VictoryHealRequestFor` | 공식 회복·성장 곡선과 실제가 다름 → MS-08 밸런스 측정 무효 | R1 | #243 | REPLACE(연결) | 공식 `BattleRewards` 경유 / MS-07 | 필요 |
| RA3-F004 | 턴 종료 일괄 공격·방어 명령 잔존, 개별 공격 API 미연결 | CONFIRMED-STATIC | P1 | `Battle/TurnFlow.cs:12,66~81`, `BattleScreenSession.cs:553~569`, `Battle/BattleContext.Attack.cs:42`(UI 호출 0) | F17·F23 위반, 공격 사이 카드 사용 불가 | R2 | #151(완료 IMP-012 후속), #239 | REMOVE(일괄)·MODIFY(연결) | RA3-W02 / MS-07 | 필요 |
| RA3-F005 | 레거시 영구 융합·융합 충전이 공식 런에서 동작, 공식 ELE 융합은 화면 미도달 | CONFIRMED-STATIC | P1 | `Cards/Fusion.cs:148~191`, `Run/RunProgression.cs:333~334`, `Run/RunState.cs:1118~1124`, `Cards/EleFusion.cs:34~39` | F51·F109 위반, ELE 핵심 기능 사용 불가 | R1·R3 | #241, #167(완료) | REMOVE(레거시)·MODIFY(UI) | #241 + RA3-W03 / MS-07 | 필요 |
| RA3-F006 | 다단 사전 선택 입력(다중 희생·2대상·원소·토큰·융합 요청)을 UI가 넘기지 않음 | CONFIRMED-STATIC(필드 미설정) / 카드별 사용 불가 LIKELY | P1 | `Cards/CardPlay.cs:83~99, 308~336`, `BattleScreenSession.cs:510~531` | NEC 희생 카드 9장 중 다중·별도 선택형, ELE SS01, 2대상 스킬(BEA SK02·SK08·GK07, COM G13·G15 등) 사용 불가 | R3 | #239·#240·#241 | MODIFY | 공통 다단 선택 / MS-07 | 필요 |
| RA3-F007 | 공식 카드·몬스터·유물·상태 설명 문구 원천 없음 | CONFIRMED-STATIC + DESIGN-GAP | P1 | CardDef 열(§10.1), RD-03 §8, RD-07 Y07, `BattleScreenView.cs:951~954` | 공식 카드 효과를 알 수 없음 | R4 | #235·#239 | ADD | RA3-W04 / MS-07 전 설계 | 불필요(정적) |
| RA3-F008 | 클래스 선택이 레거시 메타(영혼·인장)로 동작, 레거시 시작 유물·덱을 표시 | CONFIRMED-STATIC | P1 | `UI/RunMapView.cs:423~453`, `Core/UI/ClassSelectScreenSession.cs`, `Core/Run/ClassSelection.cs:56~60` | 표시와 실제 시작 덱이 다름, F91·F92 위반 | R1 | #236 | MODIFY | 공식 프로필 해금 연쇄 / MS-07 | 필요 |
| RA3-F009 | 휴식이 회복만 가능(버프·정화 없음), 임시 ContinueOnly | CONFIRMED-STATIC | P1 | `Core/UI/RestScreenSession.cs:109~126` | F77 미충족 | R1 | #244, #384 | MODIFY | `OfficialRestFlow` 연결 / MS-07 | 필요 |
| RA3-F010 | 런 정산·결과·프로필이 레거시 MetaProgression(영혼·인장·레거시 업적 수치) | CONFIRMED-STATIC | P1 | `UI/RunMapView.cs:1074~1091`, `Core/Save/MetaProgression.cs:224~`, `OfficialProfilePersistence` 런타임 참조 0 | F91·F92·F95·F99 위반, 공식 해금 연쇄 미작동 | R1 | #245·#246 | REPLACE(연결) | RA3-W01 정산 조정자 / MS-07 | 필요 |
| RA3-F011 | 함정 카드 유형·설치 상태·발동 규칙이 공식 설계·데이터·코드에 없음 | DESIGN-GAP | P1 | RP-06 F105, RD-07 Y01, CardDef kind 3종, `OfficialCardEffects.cs:9~16` | 확정 기획 "소환·마법·함정·혼합"의 함정 전략 불가 | R5 | (없음) | ADD/HOLD | UD-02 결정 → RA3-W10 / MS-07(설계·구현) | — |
| RA3-F012 | 순수 마법 덱의 보스 대응 수단 제한(피해 스킬 14/87, 광역 보스 제외, 아군 전제 스킬 다수, NEC 피해 스킬 2) | CONFIRMED-STATIC(데이터) + DESIGN-GAP | P2 | §10.5, RD-04 §11.2, F24·F33 | 자유 덱빌딩 C안 실현 제약 | R5 | (없음) | MODIFY(데이터)/HOLD | UD-04 → RA3-W11 / MS-07 설계, MS-08 수치 | MS-08 |
| RA3-F013 | 전장 레이아웃 계약이 셋으로 갈림: RD-20 §5 상하 2열, UI-REV01 상하 대치형, 기존 코드 좌우 한 줄(최신 A안과 같은 방향) | DESIGN-GAP | P1 | RD-20 §5.1, work-items DESIGN-UI-01, `BattleScreenView.cs:770~779` | #131 HOLD가 기능 UI 5건(052A·052B·053·054A·054B)·통합 3건(059A·059B·080) 포함 25건을 막음 | R6 | #131, #237~#241·#247·#248 | REPLACE(설계 계약) | RA3-W07 / MS-07 선행 | — |
| RA3-F014 | 플레이어 본체가 독립 개체로 표시·지정되지 않음 | CONFIRMED-STATIC | P1 | `BattleScreenSession` 스냅숏(플레이어 HP 텍스트만), RD-04 §11.1 | 적·보스 공격 대상, 플레이어 대상 효과를 시각적으로 알 수 없음 | R3 | #237·#238 | ADD(UI) | #237 범위 / MS-07 | 필요 |
| RA3-F015 | IMP-059A가 이미지 17건·사운드·IMP-080에 직접 의존 | CONFIRMED-STATIC | P1 | `product-dependencies.csv` IMP-059A 행 | 기능 통합이 아트·음향 완료를 기다림(최신 MS 구조와 충돌) | R7 | #247 | MODIFY(의존성) | 선행 제거, 아트·음향 통합은 MS-10·11 분리 / 재편 | — |
| RA3-F016 | IMP-080에 기능(사건 반영)·연출(속도·스킵)·음향 동기 책임이 혼재 | CONFIRMED-STATIC | P2 | work-items IMP-080 | 마일스톤 분리 불가 | R7 | #249 | 분할 | MS-07/10/11/12 / 재편 | — |
| RA3-F017 | 정본 체계 충돌: PM-01 P42·IP-00(RP/RD 정본) ↔ `CLAUDE.md`·game-design 스킬·`docs/design/README.md`(`01` §7 정본). **필수 CI `design` 잡이 레거시 `docs/design`을 정본 기대값으로 검사**(보스 HP 47~101 vs 공식 28~50). 루트 README는 레거시 게임 설명 | CONFIRMED-STATIC + DESIGN-GAP | P1 | `tools/check_design.py:20~30`, `.github/workflows/checks.yml`, `CLAUDE.md`, `.claude/skills/game-design/SKILL.md`, RD-19의 `01` D-101~106 참조 | 사람·AI가 폐기 규칙을 정본으로 적용, 공식 데이터 변경 PR이 레거시 검사 통과를 요구받을 위험 | R6 | (없음) | MODIFY(거버넌스) | RA3-W05 / REVISION-DESIGN-01 | — |
| RA3-F018 | 분기 맵은 공식 설계상 Post-MVP(RD-00 §9, RD-22 §12, RP-06 F84·F85). v4 맵 DTO는 `MidRestPositions`+방문 목록의 선형 표현(RD-19 §4 "고유 ID·유형·후속" 저장 계약보다 축약), 노드 주소·시드·인카운터가 (층,위치)에 묶임 | CONFIRMED-STATIC + DESIGN-GAP | P1(MS-09) | `Save/OfficialRunSave.cs:36~44,407,827~834`, `Run/RunMapLayout.cs`, `Run/RunState.cs:733~790`, MapSlotTemplate 45 | MS-09에서 맵·저장·UI·인카운터 동시 개편 필요 | R8 | #242(맵 UI), IMP-029A/B(완료) | REPLACE(MS-09) | RA3-W12 / MS-09, 노드 ID는 MS-07에 준비 | — |
| RA3-F019 | 인카운터가 층별 위치에 고정(일반 3개/층), 편성 최대 4기 — F04 "최대 10"은 데이터상 미사용 | CONFIRMED-STATIC | P2 | EncounterDef 25행 | 반복 플레이 다양성 부족, 랜덤 맵에서 같은 전투 반복 | R8 | IMP-041C(완료) | MODIFY(MS-09) | RA3-W13 / MS-09 | — |
| RA3-F020 | 시뮬레이터가 레거시 데이터만 사용 | CONFIRMED-STATIC | P1 | `tools/dotnet/DarkLegion.Sim/RunSimulator.cs:39` | MS-08 단일 경로 밸런스의 측정 기반 없음 | R1 | #250 | MODIFY | IMP-060 범위에 공식 카탈로그·세션 기반 명시 / MS-08 | — |
| RA3-F021 | PlayMode 8개 모두 레거시 경로로 시작, Unity 테스트 CI 없음 | CONFIRMED-STATIC | P1 | `Tests/PlayMode/*.cs`, `checks.yml` | 제품 경로 결함(RA-F01~04)을 자동 테스트가 못 잡음 | R9 | #260 | MODIFY/REPLACE | RA3-W08 / MS-07 말·MS-08 | — |
| RA3-F022 | 구현 계획 데이터 불일치: `external-dependencies.json`의 288/313 ↔ CSV 325·IP-00 350, `pending-ready-checks` 전부 PENDING, 지시서 CSV 파일명 ↔ 실제 JSON | CONFIRMED-STATIC | P3 | `docs/implementation/data/*` | 재편 시 잘못된 기준값 사용 위험 | — | — | MODIFY | 재편 때 정리 | — |
| RA3-F023 | "2층 모드 새 게임"이 클래스 선택만 건너뛰고 NEC 공식 5층 런을 시작. 2층 전용 코드(`RunMode.TwoFloors`, Meta_Currency 정산)는 잔존 | CONFIRMED-STATIC | P2 | `UI/RunMapView.cs:412~418, 1076~1091, 1308`, `Run/RunState.cs:122, 819` | 라벨과 동작 불일치 | R1 | #236 | REMOVE | RA3-W03 / MS-07 | — |
| RA3-F024 | 폐기 기능 UI 잔존: 소비 아이템 칸, 융합 성소, 메타 성장, 항상 거부되는 희생 버튼, 강화 분기 코드, 결과 화면 레거시 업적 수치 | CONFIRMED-STATIC | P2 | `RunMapView.cs:686~800, 857~885, 214~305, 1206`, `BattleScreenSession.cs:516~519` | 사용자 오인 | R1 | #236·#245 | REMOVE | RA3-W03 / MS-07 | — |
| RA3-F025 | 공식 HOL 부활 카드에서 부활 대상 선택창이 열리지 않음(뷰가 레거시 ID `HOL_SKL_004`만 검사) | CONFIRMED-STATIC(조건) / 사용 불가 LIKELY | P1 | `UI/BattleScreenView.cs:222~224`, `BattleScreenSession.cs:507~510`, CardDef `RD15_C_HOL_RK01~04` | HOL 핵심 기능 사용 불가 가능 | R3 | #240, #166(완료) | MODIFY | #240 / MS-07 | 필요 |
| RA3-F026 | 출시 기반: `companyName DefaultCompany`(저장 경로가 회사명에 묶임), OS 폰트 의존, 실행 파일 옆 JSON 의존, Debug.Log 39곳 | CONFIRMED-STATIC | P2 | `ProjectSettings.asset:15,143`, `BattleScreenView.cs:916~946`, `RunMapView.cs:613~623` | 외부 PC 글자 깨짐·저장 경로 변경·데이터 누락 | — | #235·#263 | MODIFY | RA3-W14 / 외부 PC QA 전 | 필요 |
| RA3-F027 | 새 런 시작 규칙 불일치: 제품은 교체 확인으로 진행 중 런을 덮음, 공식은 포기·정산 후에만 새 런(RD-19 §3, `TryStartNew` 거부) | CONFIRMED-STATIC | P2 | `RunMapView.cs:405~410, 490~492`, `OfficialRunCheckpoint.cs:388~392` | 전환 시 UX 변경 필요 | R1 | #236·#246 | MODIFY | RA3-W01 / MS-07 | — |
| RA3-F028 | 공식 체크포인트 세션은 튜토리얼을 항상 끔(`tutorialEnabled: false`), 튜토리얼은 NEC 1노드만 | CONFIRMED-STATIC | P2 | `OfficialRunCheckpoint.cs:396`, `BattleScreenSession.cs:290~325` | 전환 후 튜토리얼 소실 | R1 | (없음) | MODIFY | RA3-W01 Core 보완 / MS-07 | — |
| RA3-F029 | BEA 진화 진행도·조건 미표시 | CONFIRMED-STATIC | P2 | `BattleScreenSession` SlotView 필드 | BEA 차별성 이해 불가 | R3 | #241 | MODIFY | #241 / MS-07 | — |
| RA3-F030 | 맵에서 런 덱 조회 불가(장 수만) | CONFIRMED-STATIC | P2 | `RunMapView.cs:651~653`, RD-20 POP-02 | 덱 판단 불가 | — | #242 | MODIFY | #242 / MS-07 | — |
| RA3-F031 | 전투 기록(로그) 화면 없음 — 이미지·애니메이션 없는 MS-07·08에서 판정 결과 확인 수단 부족 | LIKELY | P1 | 화면 인벤토리 §9, IMP-080 범위 | 기능 테스트·밸런스 플레이 판단 곤란 | R7 | #249 | ADD | RA3-W09 / MS-07 | — |
| RA3-F032 | 턴 제한 없음 + 보스 하수인 무제한 소환 → 끝나지 않는 전투 가능(공식 결정 A-03은 포기로 탈출) | DESIGN 결정 존재 / 빈도 UNVERIFIED | P2 | RD-05 §13, RD-04 §9.2 | 사용자 피로, 시뮬레이터 비종료 | — | #254 | KEEP(규칙)+검증 | 시뮬레이터 비종료 감지 / MS-08 | MS-08 |
| RA3-F033 | 일부 효과가 데이터 열이 아닌 코드 규약(접두어·`effectIds`)으로 연결되어 단순 추적이 안 됨 | CONFIRMED-STATIC | P3 | `EnemyDataSchema.cs:17`, §10.2 | 추적·검증 비용 | — | — | KEEP | 추적표 보완 / MS-12 | — |
| RA3-F034 | QA 계약 원문(G01~G07, EXT-01~27, AUDIT-05)이 저장소·Issue에 없음 | UNVERIFIED | P2 | §21 | 재실행 기준이 없음 | — | #383 | — | PM이 원문을 저장소/Issue에 보존 / MS-08 전 | — |
| RA3-F035 | 외부 PC 종료 시 ComputeBuffer 메시지 | UNVERIFIED | P2 | 지시서 §8.4 | 원인 미확정 | — | #263 | HOLD | MS-12 조사 | 필요 |
| RA3-F036 | 오래된 주석("아군 3칸·적 5칸")과 미사용 `SlotPosition.Extra1/2` | CONFIRMED-STATIC | P3 | `BattleScreenSession.cs:109`, `Field` | 오해 유발(지시서 §6.3의 3+5 보고 원인으로 추정) | — | — | REMOVE | 정리 / MS-12 | — |
| RA3-F037 | Unity가 공식 카탈로그와 레거시 DesignData를 이중 로딩 | CONFIRMED-STATIC | P2 | `RunMapView.cs:613~624` | 데이터 원천 이중화, 배포 파일 증가 | R4 | #235 | REMOVE(후) | RA3-W04 이후 / MS-08 말~MS-12 | — |
| RA3-F038 | RP-06 F→IMP 추적이 후보 수준(승인 연결 0, 검증 증거 0) | CONFIRMED-STATIC | P2 | `rp-traceability.json` | 완료율·검증 범위 과대 해석 위험 | R9 | #262(IMP-069 최종 검증) | MODIFY | 재편 때 F 단위 담당·증거 칸 채우기 | — |

### 22.3 집계

| 구분 | 수 |
|---|---:|
| RA-F01~04 (유지·재평가) | 4 (P0 3, P1 1) |
| EXEC-03 신규 RA3-F001~F038 | 38 |
| 신규 우선순위 | P0 0 · P1 20 · P2 15 · P3 3 |
| 신규 근거 수준 (주 분류, 표 "상태" 열 첫 낱말 기준 스크립트 집계) | CONFIRMED-STATIC 32 (설계 공백 동반 4 포함) · DESIGN-GAP 2 · LIKELY 1 · UNVERIFIED 2 · 설계 결정 존재·빈도 미확인 1 (F032) |
| PROPOSAL | 별도 발견으로 세지 않음(§28 작업 후보로 분리) |

## 23. 근본 원인별 통합

공식 런 상태기계 미연결에서 나온 증상은 각각 별도 신규 Issue로 제안하지 않는다(지시서 §27.5). 공통 해결 작업 하나와 기존 Issue의 개별 수정으로 나눈다.

| 원인 | 내용 | 개별 증상 (발견 ID) | 영향 범위 | 공통 해결 작업 | 개별 추가 수정 (기존 Issue 책임) | 신규 Issue 필요성 |
|---|---|---|---|---|---|---|
| R1 이중 오케스트레이션 | Unity `RunMapView`가 레거시 `SaveFileStore`·`RunSave`·`EventFlow`·`ShopFlow`·`MetaProgression`으로 런을 진행. 공식 `OfficialRunCheckpointSession`·`Official*Flow`·`OfficialProfilePersistence`는 Core·테스트에서만 사용 | RA-F01, RA-F02, RA-F03, RA3-F001·F002·F003·F008·F009·F010·F020·F023·F024·F027·F028 | 런 전 단계(25단계 중 공식 연결 0 단계 포함) | RA3-W01: 런 진행 조정자(어댑터)를 세션 위에 세우고 저장 경계를 한 번에 v4/v3로 바꾼다 | 상점·보상 #243, 이벤트·휴식 #244, 결과·프로필 #245, 저장·오류 UI #246, 타이틀·클래스 #236, 시뮬레이터 #250 | **필요 후보 1건**(RA3-W01). #246 확장으로 흡수하는 대안 있음(UD-09 기술 권장) |
| R2 전투 입력 모델 | 임시 호환 정책(FIX-012-02)의 일괄 공격·방어가 남고 개별 공격 API가 연결되지 않음 | RA3-F004, RA-F04(보스 대상 개별 공격 불가 부분) | 전투 전체·밸런스 측정 | RA3-W02 | #239·#237 | 후보 1건(완료 IMP-011·012 후속). #239 범위 확장 대안 |
| R3 UI가 Core 입력 계약을 다 넘기지 않음 | 다단 선택·부활·진화 진행·플레이어 본체 | RA3-F005·F006·F014·F025·F029 | 클래스 차별화(NEC·ELE·BEA·HOL) | 공통 다단 선택 컴포넌트(#239 안) | #240·#241·#237 | 불필요(기존 Issue 수정) |
| R4 데이터 원천 이중화·텍스트 공백 | 공식 표에 설명 문구 열이 없고 Unity가 레거시 DesignData도 읽음 | RA3-F007·F037 | 모든 화면 | RA3-W04 | #235 | 설계 필요 후 후보 1건 |
| R5 최신 확정 기획과 공식 설계의 차이 | 함정·마법 덱 보스 대응 | RA3-F011·F012 | 자유 덱빌딩 C안 | REVISION-DESIGN-01 설계 → RA3-W10·W11 | (없음) | 설계 결정 후 후보 |
| R6 정본·설계 계약 충돌 | RP/RD ↔ `docs/design/01`, RD-20 ↔ UI-REV01 ↔ 코드 | RA3-F013·F017 | 모든 후속 작업의 판단 기준, CI | RA3-W05·W07 | #131 | 문서·거버넌스 작업(제품 Issue 아님) |
| R7 계획 구조 | 기능 통합이 아트·음향에 묶임, 책임 혼재 | RA3-F015·F016·F031 | MS-07 완료 가능성 | 의존성 재편 | #247·#249 | 분할 |
| R8 선형 맵 가정 | 맵·저장·인카운터가 (층,위치) 고정 | RA3-F018·F019 | MS-09 | RA3-W12·W13 | #242 | MS-09 후보 |
| R9 제품 경로 검증 공백 | 자동 테스트·추적표가 공식 제품 경로를 덮지 않음 | RA3-F021·F038·F034 | 모든 MS의 완료 판정 | RA3-W08 | #260·#262 | 후보 1건 |

## 24. 기능별 6판정

판정어: KEEP·MODIFY·REPLACE·REMOVE·ADD·HOLD. 이번 실행에서는 판정만 하고 실제 변경은 하지 않는다.

| 기능 | Core 판정 | Unity 판정 | 근거 | 발견 ID |
|---|---|---|---|---|
| BattleContext·Action Queue·TriggerBus·RNG·JU | KEEP | — | 공식 테스트 다수, 공식 데이터로 동작 | — |
| 전장 4+4·독립 보스 배치 | KEEP | MODIFY(보스·플레이어 본체 표시) | `BattleField.cs:96~97,661` | RA-F04, F014 |
| 턴 종료 일괄 공격·방어 명령 | REMOVE | REMOVE(명령 토글) | `TurnFlow.cs:66~81` | F004 |
| 개별 공격 `TryAttack` | KEEP | ADD(연결) | `BattleContext.Attack.cs:42` | F004 |
| 자동 공격 | HOLD | HOLD | 미결정(UD-01) | — |
| 카드 사용·Crystal·드로우 | KEEP | MODIFY(다단 선택) | `CardPlay.cs` | F006 |
| 공식 카드 효과(IMP-088~091) | KEEP | — | 182장 연결 | F033 |
| NEC 희생 | KEEP | MODIFY(다중 희생 입력, 희생 버튼 제거) | `CardPlay.cs:308~336`, `BattleScreenSession.cs:516` | F006, F024 |
| HOL 회복·부활 | KEEP | MODIFY(공식 ID 기준 부활 선택) | `BattleScreenView.cs:222` | F025 |
| ELE 공식 융합 `EleFusion` | KEEP | ADD(화면 연결) | `EleFusion.cs` | F005 |
| 레거시 영구 융합·융합 충전 | REMOVE | REMOVE | `Fusion.cs:148~191` | F005 |
| BEA 진화 | KEEP | MODIFY(진행도 표시) | — | F029 |
| 직접 피해 마법 | KEEP(데이터 MODIFY 검토) | KEEP | 피해 스킬 14/87 | F012 |
| 함정 | ADD(설계 후) | ADD(설계 후) | 설계·데이터·코드 없음 | F011 |
| 단일 경로 5층 맵(Core) | KEEP(MS-07~08) → REPLACE(MS-09) | MODIFY | `RunMapLayout`, v4 DTO | F018 |
| 2층 모드 | REMOVE | REMOVE | `RunMode.TwoFloors` | F023 |
| 공식 보상 `BattleRewards` | KEEP | REPLACE(연결) | `Rewards.cs` 레거시 경로 | F003 |
| 공식 상점 `OfficialShopFlow` | KEEP | REPLACE(연결) | | RA-F02 |
| 레거시 `ShopFlow`·`EventFlow`·`Rewards`(레거시 분기) | REMOVE(제품 경로) | REMOVE | | RA-F01·F02 |
| 공식 이벤트·특수 전투 | KEEP | REPLACE(연결) | | RA-F01 |
| 공식 휴식(회복·버프·정화) | KEEP | MODIFY | `RestScreenSession.cs:109` | F009 |
| 카드 강화(이벤트·상점·휴식) | REMOVE | REMOVE | `Events.cs:87,389~391` | F024 |
| 소비 아이템·융합 성소·메타 성장 | REMOVE | REMOVE | | F024 |
| 공식 체크포인트 저장 v4 | KEEP(맵 DTO는 MS-09 REPLACE) | REPLACE(저장 경계) | | RA-F03, F018 |
| 공식 프로필 v3·정산 1회 | KEEP | REPLACE(연결) | | F010 |
| 레거시 `SaveFileStore`·`RunSave`·`MetaProgression` | REMOVE(2단계, A-05·RD-19 §10 준수) | REMOVE | 파일은 삭제·변환하지 않음 | RA-F03 |
| 클래스 선택·해금 | KEEP(`OfficialProfile`) | MODIFY | | F008 |
| 튜토리얼 | MODIFY(세션 지원) | MODIFY | | F028 |
| 공식 텍스트 | ADD | MODIFY | | F007 |
| 이벤트 재생 계층 | KEEP(이벤트 발행) | MODIFY(기능 로그 MS-07, 연출 MS-10) | | F016, F031 |
| 시뮬레이터 | REPLACE(공식 카탈로그) | — | `RunSimulator.cs:39` | F020 |
| PlayMode 테스트 | REPLACE(공식 경로) | — | | F021 |
| CI `design` 잡 | MODIFY(정본 대상 재지정) | — | | F017 |
| 레거시 SO 426·DesignData 32 | HOLD(A-05 결정 전) → REMOVE | REMOVE | | F037 |

## 25. 기존 제품 작업 141개 개별 재평가

> **[EXEC-04 보완]** 변경분 19행(판정 변경 0)은 §45 참조. 아래 141행 원문은 보존했다.

기준: `docs/implementation/data/work-items.json`(142행 중 제품 141, DESIGN-UI-01 #131 제외) + GitHub Issue 상태(읽기 전용 조회). 완료 93 / 미완료 48로 지시서 기준과 일치한다. 완료 작업은 재개(Reopen)를 제안하지 않고, 필요한 변경은 후속 후보(RA3-W##)나 기존 미완료 Issue로 연결한다. 6판정 칸은 **작업 자체**에 대한 판정이며, 신규 기능 ADD 후보는 §28에 따로 센다. 기존 QA HOLD(#384 기록: #234·#240·#243·#244·#246·#258·#260, 그리고 #131)는 판정과 별개로 "실제 구현 근거" 칸에 표시하고 모두 유지한다.

### 25.1 결과표

| 작업 ID | Issue | 기존 상태 | 기존 책임 | 실제 구현 근거 | 6판정 | 권장 처리 | 권장 MS | 발견 ID |
|---|---|---|---|---|---|---|---|---|
| IMP-001 | #132 | 완료 (MS-01) | Core 아키텍처 및 기존 구조 검증 | Core 어셈블리 분리·결정적 구조, dotnet Core 테스트 CI 대상 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-002 | #133 | 완료 (MS-01) | 결정적 RNG 기반 | `Core/Random` 용도별 스트림, IMP-078 직렬화로 이어짐 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-003 | #134 | 완료 (MS-01) | Action Queue 실행 기반 | Action Queue 구현·테스트 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-004 | #135 | 완료 (MS-01) | TriggerBus 및 Flush | `Battle/TriggerBus.cs` TriggerEventKind 9종(함정 재사용 가능) | KEEP | 완료 이력 보존. 함정 설계 시 재사용 기반 | MS-01 | RA3-F011 |
| IMP-005 | #136 | 완료 (MS-01) | 실행 예산 및 깊이 제한 | 실행 예산·깊이 제한 구현 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-006 | #137 | 완료 (MS-01) | 비상 중단 및 오류 계약 | 비상 중단·오류 계약 구현 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-007 | #138 | 완료 (MS-01) | 런타임 데이터 및 ID 수명 | 런타임 ID 수명·레지스트리(공식 저장 v4가 사용) | KEEP | 완료 이력 보존. 랜덤 맵 노드 ID는 MS-09에서 확장 | MS-01 | RA3-F018 |
| IMP-008 | #139 | 완료 (MS-01) | Core 기반 통합 검증 | Core 기반 통합 테스트 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-036 | #140 | 완료 (MS-01) | 데이터 스키마 및 공통 검증 | 공식 16표 스키마·검증, 참조 무결성 0건 누락(§10.2) | KEEP | 완료 이력 보존. 텍스트 열 추가 시 스키마 확장 | MS-01 | RA3-F007 |
| IMP-037A | #141 | 완료 (MS-01) | Excel→JSON 내보내기 | Excel→JSON 내보내기, CI 왕복 검사 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-037B | #142 | 완료 (MS-01) | Core JSON 로더 | Core JSON 로더(공식 카탈로그+DLCF1 지문) | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-037C | #143 | 완료 (MS-01) | 데이터 검증 및 Unity 빌드 연결 | Unity 빌드 연결 — 실행 파일 옆 JSON 의존, 레거시 DesignData 병행 로딩 | MODIFY | 완료 이력 보존. 배포 위치·레거시 로딩 제거는 RA3-W14·W03 후속 | MS-07/MS-12 | RA3-F026, RA3-F037 |
| IMP-046 | #144 | 완료 (MS-01) | 저장 파일 원본 보호 | 저장 원본 보호(임시 파일·교체) | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-071 | #145 | 완료 (MS-01) | JU 및 이벤트 계약 | JU·이벤트 계약 | KEEP | 완료 이력 보존 | MS-01 | — |
| IMP-072 | #146 | 완료 (MS-01) | 공통 선택 및 AwaitChoice | 공통 선택·AwaitChoice — UI 다단 선택이 이를 쓰지 않음 | KEEP | 완료 이력 보존. UI 사용은 #239 책임 | MS-01 | RA3-F006 |
| IMP-079 | #147 | 완료 (MS-01) | TMP 및 한글 폰트 사전 검증 | TMP·한글 폰트 사전 검증 — 실제 UI는 OS 폰트(`BattleScreenView.cs:916~946`) | MODIFY | 완료 이력 보존. 폰트 적용은 #235(IMP-050C)에서 수정 | MS-07 | RA3-F026 |
| IMP-009 | #148 | 완료 (MS-02) | BattleContext 및 전투 수명 | BattleContext·수명 구현 | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-010 | #149 | 완료 (MS-02) | 전장 슬롯 및 독립 보스 | `BattleField.cs:96~97` 4+4, `:661 PlaceBoss` | KEEP | 완료 이력 보존. 표시는 #237 | MS-02 | RA-F04 |
| IMP-011 | #150 | 완료 (MS-02) | 라운드 및 턴 진행 | 턴 진행 — 턴 종료 일괄 공격(`TurnFlow.cs:66~81`, 임시 호환 정책) | MODIFY | 완료 이력 보존. 일괄 공격·방어 제거는 RA3-W02 후속(재개 아님) | MS-07 | RA3-F004 |
| IMP-012 | #151 | 완료 (MS-02) | 공격·대상 선택·도발 | 개별 공격 `TryAttack`·도발 구현, UI 미연결 | MODIFY | 완료 이력 보존. UI 연결은 RA3-W02/#239 | MS-07 | RA3-F004 |
| IMP-013 | #152 | 완료 (MS-02) | 피해·방어·반격 | 피해·방어·반격 | KEEP | 완료 이력 보존. 방어 명령 Shield 3은 F004로 정리 | MS-02 | RA3-F004 |
| IMP-014 | #153 | 완료 (MS-02) | 사망 그룹 및 제거 | 사망 그룹·제거 | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-015 | #154 | 완료 (MS-02) | 적 대기열 및 즉시 충원 | 적 대기열·즉시 충원 | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-016A | #155 | 완료 (MS-02) | 적 AI 행동 예고 | 적 행동 예고 Core — 화면 표시 부분적 | KEEP | 완료 이력 보존. 표시는 #238 | MS-02 | — |
| IMP-016B | #156 | 완료 (MS-02) | 적 행동 실행 및 재선택 | 적 행동 실행·재선택 | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-017 | #157 | 완료 (MS-02) | 보스 패턴 및 페이즈 | 보스 패턴·페이즈, 무제한 소환 규칙 | KEEP | 완료 이력 보존. 장기전 빈도는 MS-08 측정 | MS-02 | RA3-F032 |
| IMP-018 | #158 | 완료 (MS-02) | 전투 시스템 통합 검증 | 전투 통합 테스트 | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-073 | #159 | 완료 (MS-02) | 전투 포기 및 세션 종료 | 전투 포기·세션 종료(`TryForfeit`) | KEEP | 완료 이력 보존 | MS-02 | — |
| IMP-019 | #160 | 완료 (MS-03) | 클래스 및 플레이어 상태 | ClassDef baseCrystal 3·손패 10·시작 덱 10 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-020 | #161 | 완료 (MS-03) | Crystal 자원 관리 | Crystal 자원 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-021 | #162 | 완료 (MS-03) | 덱·드로우·손패·버림 | 덱·드로우·손패·버림 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-022 | #163 | 완료 (MS-03) | 공통 카드 사용 및 효과 실행 | `CardPlay` 공통 사용, `Sacrifices` 등 다단 입력 필드 존재 | KEEP | 완료 이력 보존 | MS-03 | RA3-F006 |
| IMP-023 | #164 | 완료 (MS-03) | 몬스터 생성 및 소환 | 몬스터 생성·소환 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-024A | #165 | 완료 (MS-03) | NEC 희생 및 사망 효과 | NEC 희생 Core(`CardPlay.cs:300~336`) | KEEP | 완료 이력 보존. 입력 UI는 #240 | MS-03 | RA3-F006 |
| IMP-024B | #166 | 완료 (MS-03) | HOL 회복 및 부활 | HOL 회복·부활 Core(`ReviveMax`) | KEEP | 완료 이력 보존. 부활 선택 UI는 #240 | MS-03 | RA3-F025 |
| IMP-025A | #167 | 완료 (MS-03) | ELE 융합 | 공식 `EleFusion` 구현, 레거시 `FusionSystem` 공존 | KEEP | 완료 이력 보존. 레거시 융합 제거는 RA3-W03 | MS-03 | RA3-F005 |
| IMP-025B | #168 | 완료 (MS-03) | BEA 진화 | BEA 진화 Core | KEEP | 완료 이력 보존. 진행도 표시는 #241 | MS-03 | RA3-F029 |
| IMP-026A | #169 | 완료 (MS-03) | 전투 상태이상 및 Shield | 상태이상·Shield | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-026B | #170 | 완료 (MS-03) | 노드 버프·층 디버프·정화 | 노드 버프·층 디버프·정화 Core — 제품 휴식은 회복만 | KEEP | 완료 이력 보존. 연결은 #244 | MS-03 | RA3-F009 |
| IMP-026C | #171 | 완료 (MS-03) | 고유 능력·오라·효과 출처 | 고유 능력·오라·출처 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-027 | #172 | 완료 (MS-03) | 플레이어 시스템 통합 검증 | 플레이어 시스템 통합 테스트 | KEEP | 완료 이력 보존 | MS-03 | — |
| IMP-074 | #173 | 완료 (MS-03) | 카드 키워드 및 임시 카드 수명 | 키워드·임시 카드 수명 — 함정 지연 키워드 후보 기반 | KEEP | 완료 이력 보존. 함정 A안 채택 시 확장 | MS-03 | RA3-F011 |
| IMP-075 | #174 | 완료 (MS-03) | 원소 변환 및 카드 형태 유지 | 원소 변환·형태 유지 — UI 원소 선택 없음 | KEEP | 완료 이력 보존. 입력은 #241 | MS-03 | RA3-F006 |
| IMP-028 | #175 | 완료 (MS-04) | 런 상태 및 시작 | `RunState` 시작 — 레거시 기본값·2층 모드·레거시 Sanctuary 시드 잔존(`RunState.cs:122,758~790,819`) | MODIFY | 완료 이력 보존. 레거시 분기 제거는 RA3-W03, 판정 단일화는 RA3-W01 | MS-07 | RA3-F002, RA3-F023 |
| IMP-029A | #176 | 완료 (MS-04) | 5층 45노드 맵 생성 | 5층 45노드 고정 배치(`RunMapLayout`, MapSlotTemplate 45) | KEEP | 완료 이력 보존. MS-09에서 분기 맵으로 REPLACE 대상(현재는 단일 경로 밸런스 기반) | MS-07~08 → MS-09 | RA3-F018 |
| IMP-029B | #177 | 완료 (MS-04) | 노드 및 층 이동 | 노드·층 이동(선형) | KEEP | 완료 이력 보존. MS-09 분기 이동으로 교체 대상 | MS-07~08 → MS-09 | RA3-F018 |
| IMP-030A | #178 | 완료 (MS-04) | 카드·골드·회복·TOP 보상 | 공식 `BattleRewards`(승리 회복·TOP 필수) — 제품은 레거시 `Rewards` 경로 | KEEP | 완료 이력 보존. 연결은 #243 | MS-04 | RA3-F003 |
| IMP-030B | #179 | 완료 (MS-04) | 유물 획득 및 보유 관리 | 공식 유물 12종 획득·보유 | KEEP | 완료 이력 보존 | MS-04 | — |
| IMP-031 | #180 | 완료 (MS-04) | 상점·경제·카드 제거 | `OfficialShopFlow` — 제품 미연결 | KEEP | 완료 이력 보존. 연결은 #243 | MS-04 | RA-F02 |
| IMP-032A | #181 | 완료 (MS-04) | 이벤트 시스템 | `OfficialEventFlow` — 제품 미연결 | KEEP | 완료 이력 보존. 연결은 #244 | MS-04 | RA-F01 |
| IMP-032B | #182 | 완료 (MS-04) | 휴식·버프·정화 | `OfficialRestFlow` — 제품은 회복만 | KEEP | 완료 이력 보존. 연결은 #244 | MS-04 | RA3-F009 |
| IMP-033A | #183 | 완료 (MS-04) | 런 종료·정산·영수증 | `RunSettlement`·영수증 — 제품은 `MetaProgression` | KEEP | 완료 이력 보존. 연결은 RA3-W01/#245 | MS-04 | RA3-F010 |
| IMP-033B | #184 | 완료 (MS-04) | 통계·시간·결과 스냅샷 | 통계·시간·결과 스냅숏 Core | KEEP | 완료 이력 보존. 화면은 #245 | MS-04 | RA3-F010 |
| IMP-034A | #185 | 완료 (MS-04) | 프로필·클래스 해금 | `OfficialProfile` 해금 연쇄 — 제품 클래스 선택은 레거시 메타 | KEEP | 완료 이력 보존. 연결은 #236 | MS-04 | RA3-F008 |
| IMP-034B | #186 | 완료 (MS-04) | 업적 관리 | 공식 업적 — 제품 결과 화면은 레거시 업적 수치 | KEEP | 완료 이력 보존. 연결은 #245 | MS-04 | RA3-F010, RA3-F024 |
| IMP-035 | #187 | 완료 (MS-04) | 런·프로필 통합 검증 | 런·프로필 통합 테스트(Core 한정) | KEEP | 완료 이력 보존 | MS-04 | RA3-F021 |
| IMP-076 | #188 | 완료 (MS-04) | 이벤트 특수 전투 | 이벤트 특수 전투(세션 `TryEnterSpecialEventBattle`) | KEEP | 완료 이력 보존. 연결은 #244 | MS-04 | RA-F01 |
| IMP-077 | #189 | 완료 (MS-04) | 유물 효과 실행 및 제한 | 유물 효과·제한 | KEEP | 완료 이력 보존 | MS-04 | — |
| IMP-038 | #190 | 완료 (MS-05) | 클래스 및 시작 덱 | ClassDef 4·시작 덱 | KEEP | 완료 이력 보존. 클래스 차별화 C안 수치는 MS-08 | MS-05 | — |
| IMP-039A | #191 | 완료 (MS-05) | NEC 카드 | NEC 카드 — 피해 스킬 2, 희생형 9 | KEEP | 완료 이력 보존. 마법 덱 보강 여부는 UD-04 후 MS-08 | MS-05 (수치 MS-08) | RA3-F012 |
| IMP-039B | #192 | 완료 (MS-05) | ELE 카드 | ELE 카드 | KEEP | 완료 이력 보존. 수치 MS-08 | MS-05 (수치 MS-08) | RA3-F012 |
| IMP-039C | #193 | 완료 (MS-05) | BEA 카드 | BEA 카드 | KEEP | 완료 이력 보존. 수치 MS-08 | MS-05 (수치 MS-08) | — |
| IMP-039D | #194 | 완료 (MS-05) | HOL 카드 | HOL 카드(RD15_C_HOL_RK01~04 부활) | KEEP | 완료 이력 보존. 수치 MS-08 | MS-05 (수치 MS-08) | RA3-F025 |
| IMP-039E | #195 | 완료 (MS-05) | 공용 카드 및 저주 | 공용 카드·저주 5 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-040A | #196 | 완료 (MS-05) | NEC 몬스터 및 토큰 | NEC 몬스터·토큰 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-040B | #197 | 완료 (MS-05) | ELE 몬스터 및 융합 | ELE 몬스터·FusionRecipe 21 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-040C | #198 | 완료 (MS-05) | BEA 몬스터 및 진화 | BEA 몬스터·진화 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-040D | #199 | 완료 (MS-05) | HOL 몬스터 | HOL 몬스터 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-040E | #200 | 완료 (MS-05) | 공용 몬스터 | 공용 몬스터 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-041A | #201 | 완료 (MS-05) | 일반·정예 적 | 일반·정예 적 | KEEP | 완료 이력 보존 | MS-05 (수치 MS-08) | — |
| IMP-041B | #202 | 완료 (MS-05) | 보스 및 패턴 | 보스 5종 28~50 HP | KEEP | 완료 이력 보존. 마법 덱 대응은 F012 | MS-05 (수치 MS-08) | RA3-F012 |
| IMP-041C | #203 | 완료 (MS-05) | 전투 인카운터 | 인카운터 25, 위치 고정·최대 4기 | KEEP | 완료 이력 보존. MS-09에서 풀 방식으로 MODIFY 후보 | MS-05 → MS-09 | RA3-F019 |
| IMP-042 | #204 | 완료 (MS-05) | 상태이상 및 노드 버프 | 상태이상·노드 버프 데이터 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-043A | #205 | 완료 (MS-05) | 유물 데이터 | 유물 12 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-043B | #206 | 완료 (MS-05) | 이벤트·보상·런 데이터 | 이벤트·보상·런 데이터 — 설명 문구 열 없음 | KEEP | 완료 이력 보존. 텍스트는 RA3-W04 | MS-05 | RA3-F007 |
| IMP-082 | #323 | 완료 (MS-05) | Composite Core 실행 기능 구현 — F6~F9 런타임 지원 | Composite 런타임 F6~F9 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-084 | #326 | 완료 (MS-05) | Unity 테스트 어셈블리 컴파일 호환성 복구 | Unity 테스트 어셈블리 컴파일 복구 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-085 | #333 | 완료 (MS-05) | PlayMode 테스트 계약 복구 | PlayMode 계약 복구 — 8개 모두 레거시 경로 | MODIFY | 완료 이력 보존. 공식 경로 PlayMode는 RA3-W08 | MS-07 말 | RA3-F021 |
| IMP-086 | #334 | 완료 (MS-05) | Unity Windows x64 빌드 환경 안정화 | Windows x64 빌드 안정화 — companyName 기본값 | KEEP | 완료 이력 보존. 출시 설정은 RA3-W14 | MS-05 | RA3-F026 |
| IMP-087 | #347 | 완료 (MS-05) | 공식 적·보스·인카운터 전투 런타임 연결 | 공식 적·보스·인카운터 전투 런타임 연결 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-088 | #354 | 완료 (MS-05) | 공식 카드 효과 실행 기반 및 단일·기본 복합 효과 | 공식 카드 효과 기반 | KEEP | 완료 이력 보존 | MS-05 | RA3-F033 |
| IMP-089 | #355 | 완료 (MS-05) | 공식 클래스·공용 스킬 복합 효과 런타임 | 클래스·공용 스킬 복합 효과 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-090 | #356 | 완료 (MS-05) | 공식 몬스터 특성 실행 기반 및 전투 트리거 | 몬스터 특성·전투 트리거 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-091 | #357 | 완료 (MS-05) | 진화·부활·회복 연동 몬스터 특성 | 진화·부활·회복 연동 특성 | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-044 | #207 | 완료 (MS-05) | 전체 콘텐츠 데이터 통합 | 공식 카탈로그 통합(Unity 연결은 이벤트 Editor 테스트 1곳) | KEEP | 완료 이력 보존 | MS-05 | — |
| IMP-045A | #208 | 완료 (MS-06) | 런 저장 스키마 | `OfficialRunSave` v4 — 맵 DTO 선형 | KEEP | 완료 이력 보존. MS-09에서 v5 맵 DTO(REPLACE 대상) | MS-06 → MS-09 | RA3-F018 |
| IMP-045B | #209 | 완료 (MS-06) | 프로필 저장 스키마 및 버전 | `OfficialProfileSave` v3 | KEEP | 완료 이력 보존 | MS-06 | — |
| IMP-047 | #210 | 완료 (MS-06) | 체크포인트 저장 및 이어하기 | `OfficialRunCheckpointSession` 26 API — Unity 참조 0, 튜토리얼 강제 off | KEEP | 완료 이력 보존. 튜토리얼 지원은 RA3-W01 Core 보완 | MS-06 | RA3-F001, RA3-F028 |
| IMP-048 | #211 | 완료 (MS-06) | 프로필 저장 및 정산 복구 | `OfficialProfilePersistence` 정산 복구 — Unity 참조 0 | KEEP | 완료 이력 보존. 연결은 RA3-W01 | MS-06 | RA3-F010 |
| IMP-049A | #212 | 완료 (MS-06) | 복원 및 후보 데이터 통합 검증 | 복원·지문 통합 테스트 | KEEP | 완료 이력 보존 | MS-06 | — |
| IMP-049B | #213 | 완료 (MS-06) | 저장 실패·원본 보호·정산 검증 | 저장 실패·원본 보호 테스트 | KEEP | 완료 이력 보존 | MS-06 | — |
| IMP-078 | #214 | 완료 (MS-06) | RNG 상태 직렬화 및 복원 | RNG 상태 직렬화 | KEEP | 완료 이력 보존 | MS-06 | — |
| IMP-058A1 | #215 | 미완료 (MS-07) | 픽셀 아트 제작 규격 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2a | #216 | 미완료 (MS-07) | NEC 몬스터·토큰 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2b | #217 | 미완료 (MS-07) | ELE 몬스터·융합 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2c | #218 | 미완료 (MS-07) | BEA 몬스터·진화 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2d | #219 | 미완료 (MS-07) | HOL 몬스터 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2e | #220 | 미완료 (MS-07) | 공용 몬스터 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2f | #221 | 미완료 (MS-07) | 일반·정예 적 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A2g | #222 | 미완료 (MS-07) | 보스 5종 이미지 | 미착수 | MODIFY | MS-10 이동. 보스 개별 행동 연출 포함 | MS-10 | RA3-F015 |
| IMP-058A3a | #223 | 미완료 (MS-07) | NEC 카드 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3b | #224 | 미완료 (MS-07) | ELE 카드 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3c | #225 | 미완료 (MS-07) | BEA 카드 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3d | #226 | 미완료 (MS-07) | HOL 카드 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3e | #227 | 미완료 (MS-07) | 공용 카드·저주 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3f | #228 | 미완료 (MS-07) | 유물 이미지 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A3g | #229 | 미완료 (MS-07) | 카드 프레임·UI 아이콘 | 미착수. 함정 카드 프레임 필요 여부는 UD-02 결과에 따름 | MODIFY | MS-10 이동 | MS-10 | RA3-F015, RA3-F011 |
| IMP-058A4 | #230 | 미완료 (MS-07) | 전투 배경 10종 | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058A5 | #231 | 미완료 (MS-07) | 공용 픽셀 VFX | 미착수(이미지 없음) | MODIFY | MS-10으로 이동. 플레이어 본체·맵 이미지·애니메이션(플레이어·보스 개별, 몬스터 공용 D안) 범위 추가 검토 | MS-10 | RA3-F015 |
| IMP-058B | #232 | 미완료 (MS-07) | 사운드·배경 음악 | 미착수 | MODIFY | MS-11로 이동. 음량 설정·설정 저장·행동 동기화 포함 | MS-11 | RA3-F015 |
| IMP-050A | #233 | 완료 (MS-07) | Core·Unity 바인딩 및 프리팹 | 완료. `SharedScreenRoot`·`SharedActionButton` 프리팹, 코드 생성 uGUI | KEEP | 완료 이력 보존 | MS-07 | — |
| IMP-050B | #234 | 미완료 (MS-07) | 입력 잠금·소유권·복구 | HOLD(#384). 입력 잠금 부분 존재 | MODIFY | HOLD 유지. 세션 명령 단위 입력 잠금·중복 실행 방지로 범위 갱신. 해제 조건: RA3-W01 명령 경계 확정 | MS-07 | RA3-F001 |
| IMP-050C | #235 | 미완료 (MS-07) | TMP·한글 폰트·문자열 적용 | OS 폰트, 공식 문구 원천 없음 | MODIFY | TMP 폰트 적용 + 공식 텍스트 표(RA3-W04) 소비. 레거시 DesignData 문자열 제거 | MS-07 | RA3-F007, RA3-F026, RA3-F037 |
| IMP-051 | #236 | 미완료 (MS-07) | 타이틀 및 클래스 선택 | `RunMapView.cs:405~479` 레거시 메타 클래스 선택, 2층 버튼 | MODIFY | 공식 프로필 해금·시작 덱 표시, 2층 버튼 제거, 새 런 규칙(포기·정산 후) 반영 | MS-07 | RA3-F008, RA3-F023, RA3-F027 |
| IMP-052A | #237 | 미완료 (MS-07) | 전장 배치 및 슬롯 UI | 좌우 한 줄 배치 이미 존재, 보스·플레이어 본체 없음 | MODIFY | A안 좌우 한 줄 계약 확정 후 보스·플레이어 본체 칸 추가, 최대 10 표시 용량 | MS-07 | RA-F04, RA3-F013, RA3-F014 |
| IMP-052B | #238 | 미완료 (MS-07) | 전투 HUD·행동 예고·상태 표시 | 적 예고 일부, 보스 HP·예고 없음 | MODIFY | 보스 HUD·예고, 진화 진행도, 상태 표시 | MS-07 | RA-F04, RA3-F029 |
| IMP-053 | #239 | 미완료 (MS-07) | 카드 프레임·손패·대상 선택 | 카드 프레임·대상 지정, 다단 입력 미지원, 일괄 공격 명령 | MODIFY | 공통 다단 선택, 개별 공격 입력(RA3-W02), 공식 문구 표시 | MS-07 | RA3-F004, RA3-F006, RA3-F007 |
| IMP-054A | #240 | 미완료 (MS-07) | NEC·HOL 특수 선택 UI | HOLD(#384). 희생 버튼 항상 거부, HOL 부활 레거시 ID 검사 | MODIFY | 다중 희생 입력, 공식 부활 카드 선택창. HOLD 유지 | MS-07 | RA3-F006, RA3-F024, RA3-F025 |
| IMP-054B | #241 | 미완료 (MS-07) | ELE·BEA 특수 선택 UI | ELE 공식 융합 미도달, BEA 진행도 없음 | MODIFY | `EleFusion` 연결·원소 선택, 레거시 융합 버튼 제거, 진화 진행도 | MS-07 | RA3-F005, RA3-F006, RA3-F029 |
| IMP-055 | #242 | 미완료 (MS-07) | 맵 및 노드 UI | 맵 화면 존재(선형), 덱 조회 없음, 2층·성소 잔존 | MODIFY | 단일 경로 5층 맵 UI(MS-07), 덱 조회, 노드 ID 위치 독립 준비. 분기 맵 UI는 MS-09 후보로 분리 | MS-07 (분기 MS-09) | RA3-F018, RA3-F024, RA3-F030 |
| IMP-056A | #243 | 미완료 (MS-07) | 보상 및 상점 UI | HOLD(#384). 레거시 `Rewards`·`ShopFlow` | REPLACE | 화면은 재사용, 진행 로직을 세션 `TryConfirmReward`·`TryEnterShop`… 경유로 교체. HOLD 해제 조건: RA3-W01 완료 + 공식 상점 진입 PlayMode 통과 | MS-07 | RA-F02, RA3-F003 |
| IMP-056B | #244 | 미완료 (MS-07) | 이벤트 및 휴식 UI | HOLD(#384). 레거시 `EventFlow`, 휴식 ContinueOnly | REPLACE | 이벤트를 `TryEnterEvent`/특수 전투로 교체(공식 연결 조항 추가), 휴식 버프·정화 추가. HOLD 해제 조건: RA3-W01 + 이벤트→다음 전투 PlayMode | MS-07 | RA-F01, RA3-F009 |
| IMP-057A | #245 | 미완료 (MS-07) | 결과·프로필·해금·업적 UI | 레거시 결과·업적 수치 표시 | MODIFY | 공식 정산·프로필·업적·해금 표시 | MS-07 | RA3-F010, RA3-F024 |
| IMP-057B | #246 | 미완료 (MS-07) | 저장·복구·정산·오류 UI | HOLD(#384). 레거시 `SaveFileStore` | REPLACE | 저장 경계 교체. RA3-W01을 별도 선행으로 둘지 이 Issue를 확장할지 결정(UD-09). 레거시 파일 안내(UD-07) | MS-07 | RA-F03, RA3-F001, RA3-F002 |
| IMP-059A | #247 | 미완료 (MS-07) | UI 전환·입력·재생 통합 | 미착수. 이미지 17·사운드·IMP-080 선행 | MODIFY | 아트·음향 선행 제거, 기능 화면 전환·입력 통합만 MS-07. 시각·음향 통합은 MS-10·11 | MS-07 | RA3-F015 |
| IMP-059B | #248 | 미완료 (MS-07) | 가독성·해상도·오류 통합 QA | 미착수 | MODIFY | 분할: 기능 가독성·오류(MS-07 말~MS-08) / 최종 해상도·외부 PC(MS-12) | MS-08 / MS-12 | RA3-F026 |
| IMP-080 | #249 | 미완료 (MS-07) | 이벤트 재생·속도·스킵 | 미착수. 기능·연출·음향 혼재 | MODIFY | 분할: 사건 반영·기능 로그(MS-07) / 집중 검증(MS-08) / 연출·속도·스킵(MS-10) / 음향 동기(MS-11) / 최종(MS-12) | MS-07/08/10/11/12 | RA3-F016, RA3-F031 |
| IMP-060 | #250 | 미완료 (MS-08) | 시뮬레이터 기반 및 공통 정책 | 미착수. 시뮬레이터 레거시 전용 | MODIFY | 공식 카탈로그·세션 기반으로 범위 명시 | MS-08 | RA3-F020 |
| IMP-061A | #251 | 미완료 (MS-08) | BOT-TEMPO 정책 | 미착수 | MODIFY | 소환·마법·혼합 전략 정책으로 재정의(함정은 UD-02 후) | MS-08 | RA3-F011, RA3-F012 |
| IMP-061B | #252 | 미완료 (MS-08) | BOT-SURVIVE 정책 | 미착수 | MODIFY | 생존형 정책 유지, 공식 휴식 버프·정화 반영 | MS-08 | — |
| IMP-061C | #253 | 미완료 (MS-08) | BOT-SYNERGY 정책 | 미착수 | MODIFY | 클래스별 시너지(희생·융합·진화·부활) 정책, 공식 입력 계약 사용 | MS-08 | RA3-F006 |
| IMP-062 | #254 | 미완료 (MS-08) | 전체 런 실행 정책 | 미착수 | MODIFY | 단일 경로 5층 전체 런, 비종료 전투 감지 | MS-08 | RA3-F032 |
| IMP-063 | #255 | 미완료 (MS-08) | 통계·재현성·결과 보고 | 미착수 | KEEP | 유지 | MS-08 | — |
| IMP-064 | #256 | 미완료 (MS-08) | 공식 밸런스 평가 | 미착수 | MODIFY | 단일 경로 기준 평가 + 사용자 밸런스 승인. 랜덤 맵 후 별도 재평가 없음 | MS-08 | — |
| IMP-081 | #257 | 미완료 (MS-08) | DL-HBE v1 평가 엔진 | 미착수 | KEEP | 유지(입력 데이터만 공식 카탈로그) | MS-08 | — |
| IMP-065 | #258 | 미완료 (MS-09) | 전체 Core 회귀 검증 | HOLD(#384) | MODIFY | 분할: MS-08 회귀 / MS-12 최종 회귀. HOLD 유지 | MS-08 / MS-12 | — |
| IMP-066 | #259 | 미완료 (MS-09) | 전체 런 자동화 검증 | 미착수 | MODIFY | 분할: 단일 경로(MS-08) / 랜덤 맵(MS-09) / 최종(MS-12) | MS-08/09/12 | — |
| IMP-067 | #260 | 미완료 (MS-09) | Unity EditMode·PlayMode 통합 검증 | HOLD(#384). PlayMode 레거시 경로 | MODIFY | 공식 경로 PlayMode(RA3-W08)와 연결, Unity 테스트 실행 방식(UD 대상 아님, 기술 권장). HOLD 유지 | MS-08 / MS-12 | RA3-F021 |
| IMP-068 | #261 | 미완료 (MS-09) | 45노드 실제 플레이 QA | 미착수. "45노드 실제 플레이 QA" | MODIFY | 단일 경로 실제 플레이 QA(MS-08) + 최종(MS-12)로 명칭·범위 변경 | MS-08 / MS-12 | RA3-F018 |
| IMP-069 | #262 | 미완료 (MS-09) | 최종 결함 및 출시 조건 검증 | 미착수. 추적표 담당이 전부 IMP-069 | MODIFY | 최종 결함·출시 조건(MS-12). F 단위 검증 증거 채우기 | MS-12 | RA3-F038, RA3-F034 |
| IMP-070 | #263 | 미완료 (MS-09) | Windows 빌드 및 안정 버전 검증 | 미착수 | MODIFY | MS-12 이동, companyName·폰트·배포 무결성 포함 | MS-12 | RA3-F026, RA3-F035 |

### 25.2 집계 (스크립트 계산)

| 구분 | 행 수 | KEEP | MODIFY | REPLACE | REMOVE | HOLD |
|---|---:|---:|---:|---:|---:|---:|
| 완료 | 93 | 87 | 6 | 0 | 0 | 0 |
| 미완료 | 48 | 2 | 43 | 3 | 0 | 0 |
| 합계 | 141 | 89 | 49 | 3 | 0 | 0 |

### 25.3 이동·분할·통합 후보 (판정과 별도 집계)

| 처리 | 작업 | 수 |
|---|---|---:|
| MS-10 이동 | IMP-058A1~058A5 계열 | 17 |
| MS-11 이동 | IMP-058B | 1 |
| 분할 | IMP-059B, IMP-080, IMP-065, IMP-066, IMP-067, IMP-068 | 6 |
| MS-08 유지(범위 수정) | IMP-060~064, IMP-081 | 8 |
| MS-12 이동 | IMP-069, IMP-070 (그리고 분할된 최종 검증분) | 2 |
| 선행 조건 변경 | IMP-059A(아트·음향 선행 제거), IMP-056A·056B·057A·057B·051(RA3-W01 선행 추가 후보) | 6 |
| 통합 후보 | RA3-W01 ↔ IMP-057B 확장 (UD-09 기술 권장, 둘 중 하나) | 1 |
| MS-09 교체 대상 표시(완료 이력 보존) | IMP-029A, IMP-029B, IMP-045A, IMP-041C | 4 |

판단 요약: 완료 93개 중 87개는 Core·데이터가 공식 설계대로 있어 KEEP. MODIFY 6개(IMP-011·012·028·037C·079·085)는 완료 결과물의 일부가 최신 기획 또는 제품 경로와 맞지 않는 경우로, 후속 작업에서 고친다. 미완료 48개 중 REPLACE 3개(#243·#244·#246)는 화면은 재사용하되 진행 로직을 공식 세션으로 바꿔야 하는 작업이다. REMOVE 판정을 받은 기존 작업은 없다. 레거시 제거는 작업 단위가 아니라 코드 단위(§19·§24)에서 판정했다.

## 26. 전체 의존성 분석

### 26.1 수량 대조

| 항목 | 지시서 참고값 | 실제 (스크립트 집계) | 근거 |
|---|---:|---:|---|
| 제품 의존성 | 325 | 325 (141행) | `docs/implementation/data/product-dependencies.csv` |
| 외부 선행 관계 | 25 | 25 (모두 blocker = DESIGN-UI-01) | `external-dependencies.json` `edges` |
| 전체 관계 | 350 | 350 (325+25) | IP-00 |
| `external-dependencies.json` 내부 표기 | — | product 288 / combined 313 | 파일 자체 필드. 실제 CSV와 불일치(RA3-F022) |

지시서의 `work-items.csv`·`milestones.csv`·`pending-ready-checks.csv`·`baseline-manifest.csv`는 저장소에 CSV가 아니라 JSON으로 있다(`docs/implementation/data/*.json`). `product-dependencies.csv`만 CSV다.

### 26.2 그래프 검사

| 검사 | 결과 |
|---|---|
| 순환 | 없음(DFS) |
| 이미지·음향(IMP-058*)에 이행적으로 막힌 기능·검증 작업 | IMP-059A, IMP-059B, IMP-067, IMP-068, IMP-069, IMP-070 — **최종 출시 검증까지 아트 완료를 기다리는 구조**. 최신 MS 구조(MS-08 기능 검증이 MS-10보다 앞섬)와 충돌 |
| IMP-080에 막힌 작업 | 위와 같은 6건 |
| 공식 런 세션(IMP-047)에 대한 선행이 없는 화면 | IMP-056A, IMP-056B, IMP-051 (IMP-057B는 IMP-049B를 거쳐 있음, IMP-057A는 IMP-048 없음) → **공식 연결 누락의 계획 측 원인** |
| 공식 카탈로그(IMP-044)가 선행에 없는 시뮬레이터 | IMP-060(선행 IMP-008만) → RA3-F020과 같은 원인 |
| IMP-053 → 공식 카드 효과(IMP-088) 선행 없음 | 2026 추가 작업(IMP-082~091)이 MS-07 UI 선행에 연결되지 않음 |
| IMP-052A → 공식 적·보스 연결(IMP-087) 선행 없음 | 같은 원인 |
| 폐기 기능 의존 | 직접 의존 없음. 단 IMP-055 범위 문구의 "45노드"는 고정 맵 전제 |
| 완료 작업 재개발 의존 | 없음(완료 작업은 재개하지 않고 후속 후보로 처리) |
| Ready 조건 | `pending-ready-checks.json` 142건 전부 PENDING, ready_issue_count 0 — 현재 Ready 전환 가능한 작업 없음. 이번 실행은 Ready 전환을 하지 않는다 |
| QA 책임 중복 | IMP-059B·IMP-067·IMP-068·IMP-069가 모두 "통합 검증" 성격. MS-08/MS-12 분리로 해소 권장 |
| 마일스톤 간 충돌 | MS-09(구) 검증 작업이 MS-07 아트에 막힘 → 최신 MS-08·12 구조에서 해소 |

### 26.3 #131 DESIGN-UI-01

- 계약 내용: UI-REV01 상하 대치형·곡선 슬롯 전장. 외부 선행 25건의 blocker.
- 막힌 25건 = 기능 UI 5건(IMP-052A·052B·053·054A·054B) + 이미지 17건(058A1, 058A2a~g, 058A3a~g, 058A4, 058A5) + 통합 3건(059A·059B·080). 사운드 058B ← DESIGN-UI-01 관계는 `removed` 필드에 제거 기록이 있다.
- 충돌: 최신 확정 A안(좌우 한 줄)과 다르다. 기존 코드(`BattleScreenView.cs:770~779`)는 이미 좌우 한 줄이다.
- 권장: #131을 **기능 배치 계약**(칸 수·순서·플레이어/보스 본체 위치·최대 10 표시·입력 영역 — MS-07 선행)과 **시각 계약**(픽셀 규격·곡선·연출 — MS-10)으로 나눈다. 기존 HOLD는 자동 해제하지 않는다. 기능 배치 계약이 확정·승인되면 기능 UI 5건의 외부 선행을 그 계약으로 바꾼다.

### 26.4 #247 IMP-059A

- 실제 선행 25개: 기능 7(051·054A·054B·056A·056B·057A·057B) + 이미지 16(058A2a~g, 058A3a~g, 058A4, 058A5) + 058B + 080.
- 권장: 선행에서 058A2a~058A5(16)·058B·080을 제거하고 기능 7개 + RA3-W01 + 052A·052B·053·055를 선행으로 둔다. "시각·음향 포함 최종 통합"은 MS-10·MS-11 각 마일스톤의 적용 작업과 MS-12 최종 검증으로 옮긴다.

### 26.5 #249 IMP-080

| 책임 | MS | 처리 |
|---|---|---|
| Core 사건 → 화면 상태 동기화, 기능 전투 로그(RA3-F031) | MS-07 | #249 축소 유지 |
| 집중 기능 검증 | MS-08 | MS-08 검증 작업에 포함 |
| 시각 재생·애니메이션·속도·스킵 | MS-10 | 분할 후보 |
| 음향 재생·행동 동기화 | MS-11 | 분할 후보 |
| 최종 통합 검증 | MS-12 | MS-12 검증에 포함 |

### 26.6 공식 런 통합(RA3-W01) 선행이 실제로 필요한 범위

| 필요 | 이유 |
|---|---|
| #243 IMP-056A, #244 IMP-056B, #245 IMP-057A, #246 IMP-057B, #236 IMP-051 | 세션 명령(`TryEnterShop`, `TryEnterEvent`, `TryRest*`, 정산, `TryStartNew`)을 직접 호출 |
| #242 IMP-055 (부분) | 노드 진입·완료가 세션 경유 |
| #247 IMP-059A | 통합 |

| 불필요 (병행 가능) | 이유 |
|---|---|
| #237 IMP-052A, #238 IMP-052B, #239 IMP-053, #240 IMP-054A, #241 IMP-054B | 전투 화면은 `BattleContext`·`BattleScreenSession`에 의존하며, 세션 전환과 독립적으로 진행 가능(전투 진입·종료 연결만 RA3-W01에서 처리) |
| #234 IMP-050B, #235 IMP-050C | 공통 기반 |
| MS-10·11 작업 | 기능과 분리 |

MS-07 전체를 RA3-W01 하나로 막지 않는다(지시서 §21.5).

## 27. 기존 MS07-R01~R14 재평가

기존 PM 임시 후보 14건(신규 Issue 승인 아님)을 이번 분석 결과와 대조했다. EXEC-01의 후보 19건과 같다고 가정하지 않았다.

| 후보 | 영역 | 실제 필요성 | 기존 Issue 중복·수정 | 통합 | 신규 필요 | 권장 MS | 선행 | 검증 책임 | 대응 RA3 |
|---|---|---|---|---|---|---|---|---|---|
| MS07-R01 | 2층 모드 제거 | 있음(버튼·`RunMode.TwoFloors`·Meta_Currency 정산 잔존) | #236 범위 일부 | R02와 통합 | 아니오 | MS-07 | 없음 | #236 완료 조건 | F023 → W03 |
| MS07-R02 | 미사용 레거시 제거 | 있음. 2단계(제품 경로 차단 → 코드·데이터 삭제) | 없음 | R01·R11 흡수 | 예(1건, 2단계 분리 가능) | 1단계 MS-07, 2단계 MS-08 말~MS-12 | RA3-W08(공식 경로 PlayMode) 통과, A-05 결정 | CI·PlayMode | F005·F023·F024·F037 → W03 |
| MS07-R03 | 공식·레거시 혼용 교체 | **가장 높음** | #246 확장 또는 신규 | — | 예(또는 #246 확장, UD-09) | MS-07 첫 작업 | 없음 | 세션 API 테스트 + 제품 경로 PlayMode | F001·F002 → W01 |
| MS07-R04 | 직접 피해 마법 | 부분. Core 피해 스킬은 동작, 덱 단독 보스 대응은 설계 결정 필요 | #239(입력) | R06과 통합 | 설계 결정 후 데이터 작업 | 설계 MS-07, 수치 MS-08 | UD-04 | MS-08 시뮬 | F012 → W11 |
| MS07-R05 | 함정 | 있음. 설계·데이터·코드 모두 없음 | 없음 | — | 예(설계 후) | MS-07 | UD-02 | MS-08 | F011 → W10 |
| MS07-R06 | 자유 덱빌딩·클래스 차별화 | 데이터상 공용 풀·클래스 풀 존재. 차별화 C안 수치 검증 필요 | IMP-061A~C·064 | R04·R07~R10과 묶음 | 아니오 | MS-08 | MS-07 기능 완료 | MS-08 | — |
| MS07-R07 | NEC | 희생 입력 UI 결함 | #240 | R10과 #240 | 아니오 | MS-07 | — | #240 | F006·F024 |
| MS07-R08 | ELE 융합·원소 | 공식 융합 미도달 | #241 | R09와 #241 | 아니오 | MS-07 | — | #241 | F005·F006 |
| MS07-R09 | BEA 진화 | 진행도 미표시 | #241 | — | 아니오 | MS-07 | — | #241 | F029 |
| MS07-R10 | HOL 회복·부활 | 부활 선택창 조건 결함 | #240 | — | 아니오 | MS-07 | — | #240 | F025 |
| MS07-R11 | 카드 강화 제거 | 있음(레거시 이벤트·상점) | — | R02에 흡수 | 아니오 | MS-07 | RA3-W01 | W03 | F024 |
| MS07-R12 | 카드·몬스터·보스 데이터 재평가 | 수치는 MS-08. 텍스트 열은 MS-07 | IMP-064 | R04 | 텍스트는 W04 | MS-07(텍스트)·MS-08(수치) | — | MS-08 | F007·F012·F019 |
| MS07-R13 | 튜토리얼·사용자 이해 | 세션이 튜토리얼을 끔, 튜토리얼 NEC 1노드 | 없음 | — | 범위 결정 후(UD-06) | MS-07 | UD-06 | MS-08 | F028 |
| MS07-R14 | 전체 런 통합·임시 제약 정리 | ContinueOnly 등 임시 제약 정리 | #247 | R03 이후 | 아니오(#247 수정) | MS-07 말 | W01 | #247 + W08 | F009·F015 |

## 28. 추가 독립 작업 후보 (임시 ID RA3-W##, 공식 ID·수량 미확정)

> **[EXEC-04 보완]** 신규 후보 RA3-W19·W20과 W01·W18 범위 조정은 §44.3·§43.3 참조.

| 후보 | 내용 | 처리 방식 | 대응 발견 | 권장 MS | 선행 |
|---|---|---|---|---|---|
| RA3-W01 | 공식 런 조정자: `RunMapView`의 진행 로직을 `OfficialRunCheckpointSession`·`OfficialProfilePersistence` 위의 얇은 어댑터로 교체. 공식 판정 술어 단일화, 저장 경계 v4/v3 일괄 전환, 새 런 규칙, 튜토리얼 세션 지원(Core 보완) | **신규 Issue 필요 후보** 또는 #246 확장(UD-09) | RA-F01~03, F001·F002·F003·F008·F009·F010·F027·F028 | MS-07 첫 작업 | 없음 |
| RA3-W02 | 전투 공격 모델 정리: 일괄 공격·방어 명령 제거, 개별 공격 연결 | 기존 #239 수정 또는 신규(완료 IMP-011·012의 후속) | F004 | MS-07 | 자동 공격 결정(UD-01)이 범위에 영향 |
| RA3-W03 | 레거시 제거 1단계(제품 경로 차단: 2층·강화·성소·소비 아이템·레거시 융합·메타 성장 UI) / 2단계(코드·SO·DesignData 삭제) | 신규 후보(MS07-R01·R02·R11 통합) | F005·F023·F024·F037 | 1단계 MS-07, 2단계 MS-08 말~MS-12 | W01, W08, A-05 |
| RA3-W04 | 공식 텍스트 표(카드·몬스터·유물·상태·이벤트 문구) 설계·데이터·로더 | 설계 필요 → 신규 후보 | F007 | MS-07 초 | 설계 결정(문구 원천) |
| RA3-W05 | 정본 체계 정리: `CLAUDE.md`·game-design 스킬·`docs/design/README`·`check_design.py`·CI `design` 잡의 대상 재지정 | 문서·거버넌스 작업(REVISION-DESIGN-01 범위) | F017 | MS-07 전 | 사용자 결정(UD-08) |
| RA3-W06 | 시뮬레이터 공식 카탈로그 이식 | 기존 #250 수정 | F020 | MS-08 | W01(세션 경유 시) |
| RA3-W07 | 전장 기능 배치 계약(A안) 작성, #131 분할 | 기존 #131 수정 | F013 | MS-07 선행 | 없음 |
| RA3-W08 | 공식 제품 경로 PlayMode 스모크(새 런→전투→보상→상점→이벤트→휴식→저장→이어하기→보스→정산) | 신규 후보 또는 #260 분할 | F021 | MS-07 말 | W01 |
| RA3-W09 | 기능 전투 로그·사건 표시(이미지 없이 판정 결과 확인) | #249 축소분 | F031 | MS-07 | — |
| RA3-W10 | 함정 설계·데이터·구현 | 추가 기획 필요 → 신규 후보 | F011 | MS-07 | UD-02 |
| RA3-W11 | 마법 덱 보스 대응 보강(카드 구성 또는 규칙) | 추가 기획 필요 | F012 | 설계 MS-07, 수치 MS-08 | UD-04 |
| RA3-W12 | 분기 맵: 생성기·노드 그래프·v5 맵 저장·맵 UI·중복 보상 방지 | 신규 후보(MS-09) | F018 | MS-09 | 설계(UD-05) |
| RA3-W13 | 인카운터 풀화(위치 고정 해제) | 신규 후보(MS-09) 또는 W12에 통합 | F019 | MS-09 | W12 |
| RA3-W14 | 출시 설정: companyName·제품명 확정 시점, 폰트 동봉, 데이터 동봉 방식, Debug 로그 | 기존 #235·#263 수정 | F026 | MS-07(폰트)·MS-12 | UD-10 |
| RA3-W15 | 맵 덱 조회·런 정보 팝업 | 기존 #242 수정 | F030 | MS-07 | — |
| RA3-W16 | 장기 전투 감지·시뮬 비종료 감지 | 기존 #254 수정 | F032 | MS-08 | — |
| RA3-W17 | QA 계약 원문 저장소 보존(G01~07, EXT-01~27, AUDIT-05) | PM 운영 작업(제품 Issue 아님) | F034 | MS-08 전 | — |
| RA3-W18 | 구현 계획 데이터 정합성(288/313, 선행 누락 6종) | 재편 작업에 포함 | F022, §26.2 | 재편 시 | — |

분류 집계: 기존 Issue 활용·수정 7(W02·W06·W07·W09·W14·W15·W16), 신규 Issue 필요 후보 4(W01·W03·W08·W13), 추가 기획 필요 4(W04·W10·W11·W12), 문서·운영 작업 3(W05·W17·W18). 폐기 후보: EXEC-01 계열 "소비 아이템 재설계"·"메타 성장 유지" 방향은 최신 확정 기획과 맞지 않아 후보로 두지 않는다. 범위 축소 후보: 레거시 `RunSimulator` 경로 유지·레거시 PlayMode 8개 유지·`docs/design` 이중 유지·DesignData 이중 로딩은 제거 대상. 수량은 확정하지 않는다.

## 29. 최신 MS-01~12 권장 작업 구성

> **[EXEC-04 보완]** MS 순차 실행(MS-07→08→09→10→11→12)과 MS-07 내부 순서는 §47 참조. 이 절의 병행 권장은 §47.1에서 삭제 처리.

| MS | 기존 작업 | 추가 후보 | 비고 |
|---|---|---|---|
| MS-01~06 | 완료 92개(MS-01 16·02 12·03 15·04 15·05 27·06 7) + 완료 이력 보존. 나머지 완료 1개는 MS-07 #233 | — | 재개 없음. MODIFY 6개는 후속으로 연결 |
| MS-07 | #233(완료), #234, #235, #236, #237, #238, #239, #240, #241, #242, #243, #244, #245, #246, #247, #249(축소) | W01(첫), W02, W03-1단계, W04, W07(선행), W08, W09, W10, W11(설계), W14(폰트), W15 | 텍스트·기본 도형 기반. 이미지·음향 제외. 기존 Core·Design CI 유지 |
| MS-08 | #250~#257(범위 수정), #248(기능 검증분), #258·#259·#260·#261 분할분 | W06, W11(수치), W16, W17 | 단일 경로 밸런스·사용자 밸런스 승인 |
| MS-09 | #259(랜덤 맵 자동화분), #242 분기분 | W12, W13 | 별도 전체 밸런스 재평가 없음. 경로별 편차 위험 기록만 |
| MS-10 | #215~#231(17), #249 연출분 | 플레이어 본체·맵 이미지, 플레이어·보스 개별 연출, 몬스터 공용 연출(D안), 함정 시각 효과(UD-02 후) | 기존 17건 범위 보강 |
| MS-11 | #232, #249 음향분 | 음량 설정·설정 저장 | — |
| MS-12 | #258·#260·#261 최종분, #262, #263, #248 최종분 | W03-2단계, W14(출시 설정) | 외부 PC·장시간·메모리·배포 무결성 |

## 30. 사용자 결정 필요 사항

> **[EXEC-04 보완]** UD-01~10 최종 상태(ALREADY APPROVED / OFFICIAL CONTRACT EXISTS / PM PROPOSAL / USER DECISION REQUIRED / SUPERSEDED / UNVERIFIED)는 §46 참조.

지시서 §4.6의 미확정 항목은 Claude가 확정하지 않는다. 아래 "Claude 권장"은 판단 자료일 뿐 결정이 아니다.

### 30.1 분류 총괄

| 분류 | 항목 |
|---|---|
| ALREADY-CONFIRMED (다시 묻지 않음) | 가로 일렬 전장 A안 · 자유 덱빌딩 C안 · 클래스 차별화 C안 · 애니메이션 D안 · 정식 5층 런 · 2층 제거 · MS-01~12 구조 · 이미지·음향 분리 · 단일 경로 밸런스 후 랜덤 맵 · 랜덤 맵 후 별도 재평가 없음 · 카드 강화 제거 · 독립 플레이어 본체·독립 보스 · 아군 4+적 4 · 최대 10 표시 · 플레이어 기본 공격·영구 성장·NEU 플레이 불가 · 레거시 저장(v1·v2·MetaSave) 비삭제·비변환·비읽기(**공식 RD-19 §10**, 단 지시서 §4.6은 "기존 저장 파일 호환 정책"을 미확정으로 적고 있어 PM 확인 필요 — 아래 UD-07) |
| TECHNICAL-RECOMMENDATION (Claude 기술 판단, 사용자 질문 대상 아님) | 상태기계 통합 C안(단계적, 저장 경계는 한 번에) · RA3-W01을 MS-07 첫 작업으로 · 전투 화면 작업 병행 · 노드 ID 위치 독립화 준비 · 레거시 제거 2단계 · 공식 경로 PlayMode 스모크 · #131 기능/시각 분할 · #247·#249 의존성 재편 · 판정 술어 단일화 · Unity 테스트 실행 방식(수동 기록 또는 자체 러너) |
| USER-DECISION-REQUIRED | UD-01 ~ UD-10 (아래) |
| DEFERRED | 카드·몬스터 수량, 밸런스 목표·승률, 런 소요 시간(MS-08 측정 후) · 이미지·음원 제작 수량(MS-10·11 착수 전) · 슬롯 이동·교체·회수(MS-07 기능 완료 후 필요성 재평가) |
| NOT-REQUIRED | 2층 모드 유지 여부(이미 제거 확정) · 카드 강화 대체 시스템(제거 확정, 대체 요구 없음) · 레거시 소비 아이템 재설계 · 별도 랜덤 맵 밸런스 단계 |

REV-09~11 원래 정의는 원문 미확인이라 이름을 붙이거나 재배정하지 않았다.

### 30.2 결정 항목

**UD-01 전투 공격 조작(수동 기본·전체 자동 공격 버튼·턴 종료 분리·공격 없이 턴 종료·자동 대상·중복 방지)** — REV-13
- 이유: 현 코드는 턴 종료 시 일괄 공격(임시 정책). 개별 공격 API만 있고 자동 공격 규칙은 공식 설계에 없음.
- 근거: `TurnFlow.cs:66~81`, `BattleContext.Attack.cs:42`, RD-05 §4(공격 입력 = 공격자·대상 쌍).
- 선택지: (a) 수동만 (b) 수동 + 전체 자동 공격 버튼(턴 종료와 분리) (c) 수동 + 턴 종료 시 남은 공격 자동.
- 장단점: (a) 조작 부담 큼·규칙 단순 (b) 편의 높음·대상 선정 규칙 필요 (c) 현 코드와 가깝지만 공격 없이 턴 종료가 불가능해짐.
- 영향: 기존 IMP-011·012 후속, #239·#238 입력·표시, 시뮬레이터 정책(IMP-061), 밸런스.
- Claude 권장(참고): (b). 이유: 개별 공격 API 재사용 + 편의 + 턴 종료 의미 유지.
- 미결정 시 차단: RA3-W02 범위, #239 완료 조건, MS-08 시뮬 정책. 시점: MS-07 전투 입력 착수 전.

**UD-02 함정 시스템(독립 Trap 유형 여부·설치 한도·비용·지속·발동 조건·동시 발동 순서·표시 영역·슬롯 비점유)** — REV-15
- 이유: 확정 기획 "소환·마법·함정·혼합"에 함정이 포함되나 공식 설계·데이터·코드가 없음(RA3-F011).
- 근거: CardDef kind 3종, `TriggerBus` 이벤트 9종(재사용 가능).
- 선택지: (A) 스킬 + 지연 발동 키워드 (B) 독립 Trap 카드 유형 (C) 몬스터 특성형.
- 장단점: A 데이터·저장 변경 최소, 표시 영역 별도 필요 / B 기획 의도 명확, 스키마·저장·UI·카드 프레임 변경 큼 / C 슬롯을 점유해 "슬롯 비점유" 후보와 충돌.
- 영향: CardDef·Excel·저장 v4(설치 상태 직렬화)·전장 UI(독립 표시 영역)·MS-10 프레임·시뮬 정책.
- Claude 기술 권장(참고): A. 설치 한도·비용·지속·발동은 사용자 결정.
- 미결정 시 차단: RA3-W10, 함정 전략 검증(MS-08), 함정 시각 효과(MS-10). 시점: MS-07 중반 전.

**UD-03 클래스별 복수 덱 전략 세부 구성** — REV-12·14·16
- 이유: 자유 덱빌딩 C안은 확정, 클래스별 전략 구성 세부는 미확정.
- 근거: Pool 엔트리 198, 피해 스킬 14/87.
- 선택지: 현 카드 구성 유지 후 MS-08 수치 조정 / MS-07에 카드 추가·교체.
- 권장(참고): MS-07은 현 구성 유지, MS-08 측정 후 조정. 차단: 없음(MS-08 밸런스 기준만). 시점: MS-08 초.

**UD-04 마법 덱의 보스 대응 보장 방식** — REV-14·20
- 이유: 광역 피해가 보스 본체를 제외(F33)하고 NEC 피해 스킬은 2장.
- 선택지: 단일 대상 피해 카드 보강 / 보스 대상 규칙 추가 / 현행 유지(혼합 덱 유도).
- 영향: RD-04 §11, RD-15 카드 데이터, MS-08 밸런스.
- 차단: RA3-W11, "순수 마법 덱" 전략 성립 여부. 시점: MS-08 전.

**UD-05 랜덤 맵 설계 변수(방문 노드 수·분기·합류·경로 길이)**
- 이유: 공식 설계는 분기 맵을 Post-MVP로 둠(RD-00 §9, RD-22 §12). 최신 확정은 MS-09 도입.
- 영향: RP-06 F84·F85, RD-11, RD-19 v5 맵 저장, 인카운터 풀화.
- 차단: MS-09 전체. 시점: MS-08 종료 전(MS-07에서는 노드 ID 위치 독립만 기술적으로 준비).

**UD-06 튜토리얼·도감·통계·편의 기능의 MVP 범위**
- 근거: 튜토리얼 NEC 1노드, 세션은 튜토리얼 off, 도감 없음, 통계 Core 있음·화면 레거시.
- 선택지: 튜토리얼만 MVP / 튜토리얼+통계 / 전부. 차단: #245, RA3-W01 튜토리얼 보완 범위. 시점: MS-07 초.

**UD-07 레거시 저장 파일 처리의 사용자 안내** (호환 정책 자체는 RD-19 §10 확정, 지시서 §4.6과의 표기 차이는 PM 확인)
- 선택지: 안내 없이 새 저장 사용 / 첫 실행 시 "이전 버전 저장은 이어갈 수 없음" 안내 / 레거시 이어하기만 일시 유지(비권장, RD-19와 충돌).
- 사용자 저장 파일 삭제는 미승인이므로 모든 선택지에서 파일은 남긴다. 차단: RA3-W01·#246 완료 조건. 시점: MS-07 RA3-W01 착수 전.

**UD-08 정본 체계(RP/RD ↔ `docs/design/01`) 정리와 CI `design` 잡 재지정**
- 이유: 저장소 규칙·스킬·CI가 레거시 정본을 가리킴(RA3-F017). 저장소 규칙(`CLAUDE.md`)은 사용자 지시로 작성된 것이므로 변경은 사용자 결정.
- 선택지: `docs/design`을 "레거시 기록"으로 표시하고 CI 대상을 RP/RD·공식 데이터로 바꿈 / 공존 유지(위험 지속).
- 차단: REVISION-DESIGN-01 이후 모든 데이터 PR의 검사 기준. 시점: REVISION-DESIGN-01.

**UD-09 RA3-W01의 형태 (신규 선행 작업 vs #246 확장)** — 기술 권장과 계획 구조가 겹치는 항목
- Claude 권장: 신규 선행 작업 1건(#246은 저장·오류 화면으로 유지). 이유: #243~#246이 모두 같은 조정자를 쓰므로 한 Issue에 두면 완료 조건이 커짐. 사용자/PM은 Issue 수량 관점에서 결정.

**UD-10 출시 식별 정보(companyName·제품명) 확정 시점**
- 이유: 저장 경로가 companyName에 묶임. 출시 직전 변경 시 MS-08~12 테스트 저장이 새 경로로 옮겨지지 않음.
- 권장(참고): RA3-W01 저장 경계 전환과 같은 시점에 확정. 시점: MS-07.

## 31. 공식 설계 변경 필요 영역 (REVISION-DESIGN-01 입력, 이번 실행에서 변경하지 않음)

| 문서 | 변경 필요 내용 | 근거 발견 | 조건 |
|---|---|---|---|
| RP-06 | F84·F85(맵 고정 → MS-09 분기), F105(함정 포함 범위), F17·F23(공격 조작) | F018, F011, F004 | UD-01·02·05 |
| RD-00 §9, RD-22 §12 | "가변 노드·분기 맵 = Post-MVP"를 MS-09 범위로 이동 | F018 | UD-05 |
| RD-04 §9·§11 | 마법 덱 보스 대응 규칙(필요 시) | F012 | UD-04 |
| RD-05 | 자동 공격·턴 종료 분리 규칙 | F004 | UD-01 |
| RD-07 Y01 · RD-15 | 함정 유형 또는 키워드, 카드 구성 변경 | F011, F012 | UD-02·04 |
| RD-03 §8 · RD-07 Y07 · RD-18 | 공식 텍스트 표 원천·키 규약 | F007 | 설계 |
| RD-11 | 분기 맵·인카운터 풀 | F018, F019 | UD-05 |
| RD-19 | v5 맵 저장(그래프·노드 ID·시드), 레거시 저장 안내 UX | F018, UD-07 | UD-05·07 |
| RD-20 §5 | 상하 2열 → A안 좌우 한 줄, 플레이어·보스 본체 위치, 최대 10 표시 용량, 기능 로그 | F013, F014, F031 | 확정 사항 반영 |
| UI-REV01(#131 계약) | 기능 배치 / 시각 계약 분리 | F013 | 기술 권장 |
| TECH-01/01B | 상태 권한(세션 단일 권한), 판정 술어 단일화 — **이번 실행에서 원문 미분석**(§34) | F001, F002 | 원문 대조 필요 |
| PM-01 P42 · IP-00 | 정본 문구와 저장소 규칙 정합 | F017 | UD-08 |
| IP-02·03·04 | MS-10·11·12 신설, MS-07~09 재정의, 선행 누락 6종 보완, #131·#247·#249 재편 | §26 | 재편 |
| 저장소 규칙 `CLAUDE.md`·`.claude/skills/game-design`·`docs/design/README.md`·`tools/check_design.py`·`.github/workflows/checks.yml` | 정본 대상 재지정 | F017 | UD-08 |
| 구현 계획 데이터 | `external-dependencies.json` 288/313, `rp-traceability.json` imp 칸 공백 | F022, F038 | 재편 |

## 32. 권장 개발 순서

> **[EXEC-04 보완]** 병행 행(1·2·4·8·9)은 단일 작업 원칙에 따라 §47에서 순차로 정정.

| 순서 | 작업 | 선행 조건 | 병행 |
|---|---|---|---|
| 0 | REVISION-DESIGN-01: UD-01·02·04·06·07·08·10 결정, RD-20 A안 기능 배치 계약(W07), 텍스트 원천(W04 설계), 정본 체계(W05), 계획 재편 | 사용자 승인 | — |
| 1 | MS-07-a: **RA3-W01 공식 런 조정자**(저장 경계 v4/v3 일괄 전환, 판정 술어 단일화, 새 런 규칙, 튜토리얼 세션 지원) | 0의 UD-07·09·10 | 2와 병행 |
| 2 | MS-07-b: 전투 화면 #237·#238·#239·#240·#241 + W02(공격 모델) + W09(기능 로그) | W07, UD-01 | 1과 병행 |
| 3 | MS-07-c: 런 화면 #236·#242·#243·#244·#245·#246 (세션 명령 경유) + W15 | W01 | — |
| 4 | MS-07-d: 함정 W10, 텍스트 W04, 폰트 #235·W14 일부 | UD-02, W04 설계 | 2·3과 일부 병행 |
| 5 | MS-07-e: W08 공식 제품 경로 PlayMode 스모크 → W03 1단계(레거시 제품 경로 차단) → #247 기능 통합 | 1~4 | — |
| 6 | MS-08: W06 시뮬 이식 → IMP-060~064·081 → 클래스·전략별 실제 플레이 → 결함 수정 → 단일 경로 밸런스 → 사용자 밸런스 승인 | MS-07 완료 | W03 2단계 일부 |
| 7 | MS-09: W12 분기 맵(생성·v5 저장·UI·중복 보상 방지) + W13 → 기능 테스트·회귀 | UD-05, MS-08 승인 | — |
| 8 | MS-10: 이미지 규격 → 플레이어·몬스터·보스·카드·유물·배경·맵 → 개별/공용 애니메이션 → 시각 효과 → 속도·스킵 → 시각 QA | MS-07 기능 배치 계약 | MS-09와 일부 병행 가능(맵 이미지는 MS-09 후) |
| 9 | MS-11: 음향 규격·라이선스 → 재생 구조 → 행동·UI 음향·BGM → 음량·설정 저장 → 동기화 QA | MS-07 이벤트 계층 | MS-10과 병행 |
| 10 | MS-12: W03 2단계 마무리 → 전체 회귀·자동화·Unity 통합 → 외부 PC·장시간·메모리 → 출시 빌드·배포 무결성 → 사용자 출시 승인 | MS-08~11 | — |

## 33. 후속 GitHub 재편 준비 사항 (실행하지 않음, 실행용 MD 작성하지 않음)

| 영역 | 준비 내용 |
|---|---|
| 기존 제품 Issue 처리 방향 | §25 표 그대로: 완료 93 보존(재개 없음), 미완료 48은 MODIFY 43·REPLACE 3·KEEP 2, 이동(MS-10 17·MS-11 1·MS-12 2), 분할 6 |
| 신규 Issue 필요 후보 | §28 RA3-W01·W03·W08·W13(+ 기획 후 W04·W10·W11·W12). 수량 미확정 |
| Milestone | MS-10·MS-11·MS-12 신설, MS-07~09 설명 재정의. 기존 MS-09(검증)는 의미가 바뀌므로 이름 충돌 주의(기존 "MS-09 = 최종 검증" Issue 6개가 새 "MS-09 = 랜덤 맵"으로 잘못 묶이지 않게 이동 순서를 먼저 정할 것) |
| Projects | 상태 열·마일스톤 필드 재매핑. Ready 전환 없음 |
| 구현 계획 데이터 | `work-items.json`·`milestones.json`·`product-dependencies.csv`·`external-dependencies.json`·`pending-ready-checks.json` 동시 수정. `check_implementation_plan.py`가 CI `design` 잡에서 돌므로 데이터와 검사기를 한 PR에서 바꿔야 CI가 통과 |
| 선행 의존성 | §26.2 누락 6종 추가, #247 아트·음향 선행 제거, #131 외부 선행을 기능 배치 계약으로 교체 |
| Ready 조건 | 현 142 PENDING 유지. 재편 후 새 Ready 조건(기능 배치 계약 승인, RA3-W01 완료 등)을 정의 |
| 기존 QA·HOLD | #384 HOLD 8건(#131·#234·#240·#243·#244·#246·#258·#260)·AUDIT-05·M10 FAIL 기록 보존. 해제 조건을 Issue 본문에 명시하되 해제는 하지 않음 |
| 완료 이력 | 닫힌 Issue는 다시 열지 않고 후속 Issue에서 참조 |
| 기술적 제약 | GitHub API 속도 제한·부분 실패 시 재실행에서 Issue 중복 생성 위험 → 멱등 키(임시 ID를 본문 표식으로) 사용, 단계별 검증 후 다음 단계 |
| 승인 계약 | 기존 PR 병합 승인·동일 작성자 병합 예외 승인·main 별도 통합 승인 계약 유지 |
| 최종 검증 | 재편 후 Issue·Milestone·Projects·계획 데이터 4자 대조, `check_implementation_plan.py` 통과 |

## 34. 분석 커버리지

> **[EXEC-04 보완]** EXEC-04 최종 커버리지는 §50.1 참조.

"실제 분석 완료" = 본문을 읽고 근거로 사용. "부분 분석" = 목차·일부 절만 읽음. 단순 열람은 완료로 세지 않았다.

| 영역 | 전체 대상 | 실제 분석 완료 | 부분 분석 | 미분석 | 제외 | 근거 |
|---|---|---|---|---|---|---|
| RP | RP 문서 + RP-06 F 목록 | RP-06 F 목록(114개 추적표 기준) | RP 본문(목차·F 정의 위주) | RP 서술부 일부 | — | §6 |
| RD-00~22 | 23 | RD-19, RD-22 전문 | RD-00~14 목차 전체 + RD-04 §9·§11, RD-05 §4, RD-07 §6, RD-12 일부, RD-20 §5 | RD-15·16·17·18·21 본문, RD-20 나머지 | — | §5 |
| TECH | TECH-01, TECH-01B | 0 | 0 | 2 | — | 이번 실행에서 열지 않음 |
| PM-00~08 | 9 | 9 | 0 | 0 | — | §5 |
| IP-00~08 | 9 | 7 (00·01·02·04·05·06·07) | 08(승인 이력, 표 일부) | 03(작업 분해 서술 — 데이터 JSON으로 대체) | — | §5, §26 |
| 요구사항 추적성 | 114 F | 114 | — | — | — | §6 |
| Core | `Assets/_Project/Scripts/Core` 전체 | 런·저장·전투·카드·보상·상점·이벤트·휴식·정산 경로(호출 경로 단위) | 상태이상·키워드 세부 | — | — | §7 |
| Unity | `Scripts/UI`·씬·프리팹 | `RunMapView`·`BattleScreenView` 전체 경로 | 기타 보조 스크립트 | — | Packages·Library(생성물) | §8 |
| 씬 | 1 | 1 | — | — | — | §8 |
| 프리팹 | 2 | 2 | — | — | — | §8 |
| 공식 데이터 | 16표 644행 | 16표 행 수·참조 무결성 전체 | 수치 밸런스 평가(MS-08 몫) | — | 레거시 DesignData 32(레거시로만 확인) | §10 |
| 테스트 | dotnet Core·EditMode·PlayMode | PlayMode 8 전부, 세션 사용 EditMode 5, CI | dotnet 테스트 개별 본문 | — | 실행(금지) | §20 |
| 구현 계획 | data 11 파일 | work-items·dependencies·external·pending·rp-traceability | milestones·baseline-manifest | duplicate-responsibility·rc-mapping·historical-test-mapping·operating-rules | — | §26 |
| 기존 제품 Issue | 141 + #131 | 141 개별 판정 | Issue 댓글 전문(선택 열람) | — | — | §25 |
| QA·HOLD | G01~07·EXT-01~27·AUDIT-05·M10 | PR 본문(#365·#383·#384·#385·#386) 기록 | — | 계약 원문(저장소·Issue에 없음) | — | §21 |
| v0.5 기획서 | 1 | 0 | 0 | — | 접근 불가(UNVERIFIED) | §4 |

## 35. 미확인 사항 및 실제 검증 필요 영역

> **[EXEC-04 보완]** EXEC-04 추가 항목은 §50.2, §43.5 참조.

| 항목 | 상태 | 필요한 검증 |
|---|---|---|
| RA-F01 이벤트 후 다음 전투 예외 | 기존 QA 증거 + 정적 경로 | 공식 경로 PlayMode(RA3-W08) |
| RA-F02 상점 구매 후 예외 | LIKELY | 같음 |
| RA-F03 이어하기 시 지속 효과 소실 | LIKELY | 저장→재시작→상태 비교 |
| RA-F04 보스전 진행 가능성 | UNVERIFIED | 실제 보스전 플레이 |
| RA3-F002 판정 술어 불일치의 실제 발현 | LIKELY | 저장 계층 경로(상점·성소 후) 재현 |
| RA3-F006·F025 카드별 사용 불가 | LIKELY | 카드별 PlayMode |
| RA3-F032 장기 전투 빈도 | UNVERIFIED | 시뮬레이터(MS-08) |
| RA3-F034 QA 계약 원문 | UNVERIFIED | PM 원문 제공 |
| RA3-F035 ComputeBuffer 메시지 | UNVERIFIED | 외부 PC 재현(MS-12) |
| TECH-01/01B 대조 | 미분석 | 다음 실행에서 원문 대조(상태 권한 결론 영향 확인) |
| RD-15~18·21, RD-20 나머지 | 미분석 | 카드·몬스터·적 설계 의도, UI 세부 대조 |
| v0.5 기획서 | 접근 불가 | 사용자 제공 시 대조 |
| dotnet·Unity 테스트 결과 | 실행 금지로 미확인 | CI 결과 열람 또는 후속 실행 |

## 36. 최종 판정 및 변경 이력

> **[EXEC-04 보완]** EXEC-04 최종 판정은 §53.1, 정정 목록은 §53.2 참조. 아래 36.1은 EXEC-03 당시 판정으로 보존한다.

### 36.1 최종 판정

**PM REVIEW REQUIRED — REVISION-AUDIT-01 EXEC-03 PARTIALLY COMPLETED**

사유: 필수 분석 영역 중 TECH-01/01B(미분석), RD-15·16·17·18·21 본문과 RD-20 나머지(미분석), IP-03 서술부, 구현 계획 데이터 4개 파일이 남았다. 지시서 §33 기준상 필수 영역 미분석은 PARTIALLY COMPLETED다. 상태기계 통합·141개 재평가·의존성·결정 사항 등 핵심 결과는 완료했다.

### 36.2 재개 정보 (§29.7)

- 기준선: develop 9d03bd2adc2ecb92268856eb403b34761ba62004 / tree 1982203b2d88fcc88ca2b8c58fbdc1f29c520dc5 / main 9d60458e5877d136888f56ea7d19b98e71591424.
- 완료 영역: §1~§33 결과물 전부, 141개 표.
- 미완료 영역: §34 "미분석" 칸.
- 다음 시작 위치: TECH-01 → TECH-01B → RD-20 전문 → RD-15~18·21 → IP-03 → 계획 데이터 4개 파일 순. 각 대조 결과로 §15(상태 권한)·§22(발견)·§31(설계 변경)을 갱신.
- 발견 ID: RA-F01~04, RA3-F001~F038. 다음 신규는 RA3-F039부터. 작업 후보는 RA3-W19부터.
- 재개에 필요한 자료: 이 보고서, develop 기준선 트리(저장소 읽기 전용).

### 36.3 변경 이력

| 버전 | 일자 | 내용 |
|---|---|---|
| EXEC-01 | 이전 세션 | "PM REVIEW REQUIRED — INDEPENDENT AUDIT PARTIALLY COMPLETED". 이 보고서가 대체(복원 아님). 해당 파일은 같은 Cloud 스크래치 영역 루트에 남아 있으나 이번 보고서의 근거로 쓰지 않음 |
| EXEC-02 | 이전 세션 | BLOCKED(스크래치 소실). 분석 없음 |
| EXEC-03 | 2026-12-21 | 전체 통합 독립 분석. EXEC-01·02 대체. EXEC-01의 일부 사실 오류 정정(카드 유형 90/87/5, 2층 버튼 동작, 희생 카드 효과 연결 방식) |
| EXEC-04 | 2026-12-21 | 최종 독립 분석 보완. §37~§53 추가, 정정 10건(§53.2). 판정: PM REVIEW REQUIRED — REVISION-AUDIT-01 EXEC-04 PARTIALLY COMPLETED |

## V01~V64 검증 결과

> **[EXEC-04 보완]** 아래는 EXEC-03 당시 판정이다. EXEC-04 최종 재판정은 §51 참조.

| ID | 항목 | 결과 | 근거 |
|---|---|---|---|
| V01 | 사용자 EXEC-03 승인 확인 | PASS | 사용자 메시지 승인 문구 원문 확인(§1) |
| V02 | Cloud 환경 확인 | PASS | 원격 컨테이너, 저장소 `/home/user/game` |
| V03 | develop·Tree·main 기준선 | PASS | `git ls-remote` + 원격 추적 참조 일치(§2) |
| V04 | EXEC-01·02 이력 구분 | PASS | §3, §36.3 |
| V05 | 기존 보고서 부재를 차단 조건으로 쓰지 않음 | PASS | §3 |
| V06 | RA-F01~04 추적성 보존 | PASS | §22.1 |
| V07 | 유실 ID 임의 복원 없음 | PASS | 신규는 RA3-F001부터, EXEC-01 P1·19·11 번호 미사용 |
| V08 | 기존 PM 분석 근거 재사용 | PASS | §3, §7.2 대조(PM 서술 정확성 확인) |
| V09 | 최신 확정 기획 보존 | PASS | §4, §30.1 |
| V10 | v0.5 접근 여부 명시 | PASS | §4(접근 불가, UNVERIFIED) |
| V11 | RP 전체 분석 | PARTIAL | F 목록 114 완료, 서술부 일부 |
| V12 | RD-00~22 전체 분석 | PARTIAL | §34 |
| V13 | TECH 전체 분석 | FAIL | 미분석(§34) |
| V14 | PM-00~08 | PASS | 9개 전문 |
| V15 | IP-00~08 | PARTIAL | 03·08 부분 |
| V16 | 요구사항 추적성 | PASS | §6 114행 |
| V17 | Core 전체 | PARTIAL | 경로 단위 완료, 세부 일부(§34) |
| V18 | Unity 전체 | PASS | §8 |
| V19 | 씬·프리팹 | PASS | 씬 1·프리팹 2 |
| V20 | 화면 인벤토리 | PASS | §9 |
| V21 | 16표 분석 | PASS | §10 |
| V22 | 행 수 대조 | PASS | 644행 |
| V23 | 전투·보스 | PASS | §11 |
| V24 | 자유 덱빌딩 | PASS | §13 |
| V25 | 마법 전략 | PASS | §13, F012 |
| V26 | 함정 전략 | PASS | §13, F011(부재 확인 + 대안) |
| V27 | NEC | PASS | §12 |
| V28 | ELE | PASS | §12 |
| V29 | BEA | PASS | §12 |
| V30 | HOL | PASS | §12 |
| V31 | 런 호출 경로 25단계 | PASS | §14 |
| V32 | 상태기계 지원 범위 | PASS | §15 (26 API + 저장소 2) |
| V33 | 상태 권한 | PARTIAL | §15 완료, TECH 원문 대조 없음 |
| V34 | 통합 대안 비교 | PASS | §15 A/B/C |
| V35 | 영향 매트릭스 | PASS | §15 |
| V36 | 선행 의존성 | PASS | §26.6 |
| V37 | RA-F01~04 재평가 | PASS | §22.1 |
| V38 | 저장·복원·정산 | PASS | §17 |
| V39 | 경제·메타 | PASS | §16 |
| V40 | UX·편의 | PASS | §18 |
| V41 | 레거시 제거·재사용 | PASS | §19, §24 |
| V42 | 테스트·CI | PASS | §20 |
| V43 | QA·HOLD 원문 확인 시도 | PASS | §21(시도·결과: 원문 없음) |
| V44 | 완료 93 개별 | PASS | §25(93행) |
| V45 | 미완료 48 개별 | PASS | §25(48행) |
| V46 | 141 결과표 | PASS | §25(141행, 스크립트 계수) |
| V47 | 구현 계획·의존성 | PARTIAL | §26 완료, 계획 데이터 4개 파일 미분석 |
| V48 | #131·#247·#249 | PASS | §26.3~26.5 |
| V49 | MS07-R01~14 | PASS | §27 |
| V50 | 독립 작업 발굴 | PASS | §28 |
| V51 | 기존 Issue와 중복 확인 | PASS | §27·§28 "처리 방식" 열 |
| V52 | 사용자 결정 정리 | PASS | §30 |
| V53 | MS-01~12 구조 유지 | PASS | §29 |
| V54 | GitHub 재편 준비 | PASS | §33 |
| V55 | QA 실패·HOLD 보존 | PASS | §25·§33(해제·변경 없음) |
| V56 | 제품 코드·문서·데이터 변경 없음 | PASS | `git status` 깨끗(작업 트리 변경 없음), 보고서는 저장소 밖 |
| V57 | GitHub 변경 없음 | PASS | 읽기 전용 API 조회만 |
| V58 | Git 참조·작업 상태 변경 없음 | PASS | fetch·pull·checkout·commit·push 없음, `git ls-remote`만 |
| V59 | 테스트·Unity·빌드·Player 실행 없음 | PASS | 실행하지 않음 |
| V60 | 최종 보고서 1개 | PASS | 이 파일 1개 |
| V61 | 커버리지·미확인 명시 | PASS | §34·§35 |
| V62 | 전문·무결성 재확인 | PASS | 제출 전 줄 수·바이트·SHA-256·필수 섹션·141행 재검사(채팅 보고에 값 기재) |
| V63 | 실제 MD 제출 | PASS | 파일 첨부로 제출(채팅 보고 참조) |
| V64 | 후속 자동 착수 없음 | PASS | REVISION-DESIGN-01 미착수, 제출 후 종료 |

무결성 값(줄 수·바이트·SHA-256)은 파일 자신 안에 넣으면 값이 바뀌므로 채팅 최종 보고에 적는다.

---

# EXEC-04 최종 독립 분석 보완 (REVISION-AUDIT-01 EXEC-04 FINAL INDEPENDENT AUDIT SUPPLEMENT)

이 아래(§37~§53)는 EXEC-04에서 추가한 내용이다. §1~§36과 "V01~V64 검증 결과" 표는 EXEC-03 원문 그대로 보존했다. 원문 절 안에는 "**[EXEC-04 보완]**" 표식이 붙은 한두 줄 안내만 덧붙였고, 원래 문장은 지우거나 고치지 않았다. EXEC-03 판단이 EXEC-04에서 바뀐 곳은 원문을 남긴 채 §53.2 변경 이력과 해당 보완 절에 "정정"으로 적었다.

## 37. EXEC-04 기준선·재사용·EXEC-03 무결성

### 37.1 실행 조건

| 항목 | 값 |
|---|---|
| 실행 ID | REVISION-AUDIT-01 EXEC-04 (FINAL INDEPENDENT AUDIT SUPPLEMENT) |
| 사용자 승인 | 사용자가 붙여 넣은 PM 지시서(A안 승인)로 STEP-00~16 수행. 중간 승인 요청 없음 |
| 작업 방식 | 읽기 전용 정적 분석. 같은 Cloud 세션의 스크래치 영역에서 EXEC-03 보고서를 그 자리에서 갱신 |
| 작성일 | 2026-12-21 |
| 대상 파일 | `DarkLegion_REVISION-AUDIT-01_독립분석_보고서.md` (EXEC-03 산출물과 같은 파일, 저장소 밖 스크래치 영역 `exec03/` 폴더) |

### 37.2 기준선 재확인 (STEP-00)

| 항목 | 값 | 결과 |
|---|---|---|
| develop HEAD | `9d03bd2adc2ecb92268856eb403b34761ba62004` | `git ls-remote` 일치 |
| develop Tree | `1982203b2d88fcc88ca2b8c58fbdc1f29c520dc5` | 일치 |
| main HEAD | `9d60458e5877d136888f56ea7d19b98e71591424` | 일치 |
| 로컬 작업 브랜치 | `claude/wizardly-ride-7yfncw` (= main HEAD), `git status --porcelain` 비어 있음 | 변경 없음 |
| 분석 대상 | EXEC-03과 같은 develop 트리 사본(저장소 밖) | 재사용 |
| v0.5 기획서 | 컨테이너 전체 검색에서 찾지 못함 | UNVERIFIED (§48) |

### 37.3 EXEC-03 원본 무결성 (STEP-00)

| 항목 | EXEC-03 보고값 | EXEC-04 시작 시 실측 | 결과 |
|---|---|---|---|
| 줄 수 | 1,349 | 1,349 | 일치 |
| 바이트 | 162,724 | 162,724 | 일치 |
| SHA-256 | `3ed6495ac35e3de24fd279b1649bc6c5f2c9ad7179ed0bf9be07e933f8318158` | 같은 값 | 일치 |
| 절 구성 | §1~§36 + V01~V64 표 | 같음 | 일치 |
| 발견 | RA-F01~04, RA3-F001~F038 (42개) | 42개 | 일치 |
| 작업 후보 | RA3-W01~W18 | 18개 | 일치 |
| 141개 표 | 완료 93 / 미완료 48 | 93 / 48 | 일치 |

EXEC-01 보고서(스크래치 영역 최상위)는 열지도 고치지도 않았다.

### 37.4 재사용 범위

- EXEC-03의 결과(§1~§36, 141개 표, 발견 42개, 후보 18개, UD-01~10)를 모두 재사용했다. 처음부터 다시 분석하지 않았다.
- 이미 끝난 데이터 참조 무결성(16표 644행) 검사는 다시 하지 않았다. 대신 RD-15·RD-18 본문과 데이터의 의미 대조만 새로 했다(§39).
- EXEC-01 시점에 읽기 전용으로 받아 둔 Issue 목록(386건)과 댓글 6건을 다시 썼다. 이번 실행에서 GitHub 추가 조회는 하지 않았다.

### 37.5 EXEC-03에서 남긴 미분석 영역 목록 (STEP-01)

| 영역 | EXEC-03 상태 (§34) | EXEC-04 처리 |
|---|---|---|
| TECH-01, TECH-01B | 미분석 (V13 FAIL) | 전문 분석 (§38) |
| RD-15·16·17·18(+부록)·21 본문 | 미분석 | 전문 분석. 표는 스크립트로 데이터와 대조 (§39) |
| RD-20 나머지 | 미분석 | 전문 분석, 코드 대조 (§39) |
| RD-00~14 본문 | 목차·일부 절만 | RD-02·RD-11 전문 추가. 나머지 12개 문서는 부분(§39.8, 남은 제한) |
| RP 서술부 | 일부 | RP-01~06 서술부 분석. RP-00 색인 본문은 부분 (§40.1) |
| IP-03 서술부, IP-08 나머지 | 부분 | 전문 (§40.2) |
| 구현 계획 데이터 4개 파일 | 미분석 | 전수 분석 (§41) |

## 38. TECH-01·TECH-01B 전문 분석 (PM-F01)

저장소의 TECH 문서는 `docs/tech/` 아래 두 개뿐이다(TECH-01 303줄, TECH-01B 284줄). 둘 다 처음부터 끝까지 읽었다. TECH-01B는 사용자 승인 문서이며 TECH-01과 충돌하면 TECH-01B가 우선한다.

### 38.1 TECH-01 요점

- 판정: CONDITIONAL PASS. 당시 Core 약 1.2만 줄, UI 약 3,500줄(화면 10개).
- 문서가 적은 "Excel → JSON → ScriptableObject" 흐름은 실제로 "JSON 직접 로드"이고 SO 426개는 런타임에서 쓰이지 않는다(R-05).
- 기획 항목 적합성 A-01~A-18: 보스 본체 슬롯 밖(A-03 REWORK+NEW), 개별 공격(A-04 REWORK), 전투 한정 융합(A-08 REWORK), 분기 맵(A-14 DEFER — 단 TD-07에서 노드 고유 ID를 지금 부여하라고 권고), 메타(A-15 REWORK), 봇(A-17 REWORK).
- 위험 R-01~R-12. 이 중 R-06은 "DesignData를 빌드 옆에 복사(Windows 전용)"로, RA3-F026(실행 파일 옆 JSON 의존)과 같은 내용이다.
- 기술 결정 TD-01~TD-10: TD-02 런 소유·전투 소유 상태 분리, TD-03 보스 본체와 하수인을 같은 대상 규칙으로, TD-05 입력 잠금은 Core 상태에 둔다, TD-07 노드 고유 ID, TD-08 새 저장 버전(v1/v2는 건드리지 않음), TD-09 이미지 조회 지점 하나.

### 38.2 TECH-01B 요점 (승인, TECH-01보다 우선)

| 영역 | 계약 | 현재 코드 | 관계 |
|---|---|---|---|
| 아키텍처 | P-01 Core가 유일한 진실 원천, P-02 판정과 연출 분리, P-03 레거시 저장 호환(당시 미결 → RD-19 §10에서 확정) | Core 분리는 지켜짐. 런 진행은 Unity `RunMapView`가 레거시 객체로 수행 | RA3-F001(R1)과 정면 충돌. 공식 기술 계약 위반으로 근거 보강 |
| 사건 목록 | §2·§5 E-01~E-07 사건 목록 결정성. 연출은 사건 목록을 재생 | `JudgmentEventBatch`·`BattleEventRecord`·`IBattleEventSink`·`RecordingBattleEventSink`가 Core에 있음(`Core/Battle/JudgmentUnitContract.cs:258,369,459,467`). UI 참조 0건, UI는 스냅숏 동기화만 함 | 기능 로그(RA3-W09)와 MS-10 연출의 기반은 있음. MS-07 기능 단계는 스냅숏 동기화로 충분(RD-02 §7 복구 경로와 일치) |
| 입력 잠금 | §3 입력 금지 상태 6종, TD-05 | 입력 잠금이 화면 쪽에 일부 있음 | #234 범위 근거 보강 |
| 저장 | §4 S-01~S-07 안정 상태에서만 저장 | 공식 세션은 이 규칙을 따름. 제품 경로는 레거시 v2 | RA-F03 근거 보강 |
| 턴 상한 | §5 MaxTurnCount 30과 F26 충돌 | `BattleLimits.MaxTurnCount = MeasurementTurnGuard`(1000). `RunSimulator.cs` 165·205·303에서만 사용 | 해소됨(F26·DD-06과 일치). 새 발견 없음 |
| UI 구성 | TB-09 프리팹 배치 + 코드 바인딩 | 프리팹 2개(`SharedScreenRoot`·`SharedActionButton`), 나머지는 코드 생성 | #233 완료 범위와 일치. 추가 프리팹화는 MS-10 시각 단계 몫 |
| 글꼴 | TB-10 TMP 방향 | `TMP_Text`·`TextMeshPro` 참조 0건, OS 글꼴 사용 | RA3-F026·#235 근거 보강 |
| 데이터 | TB-11~TB-14 JSON 유지, SO 보존(삭제 금지, P-04) | JSON 직접 로드, SO 미사용·보존 | 일치. 레거시 제거 2단계(RA3-W03)에서 SO는 "보존" 계약을 먼저 바꿔야 삭제 가능 |
| 단일 규칙 원천 | TB-12 게임·테스트·시뮬레이터가 같은 데이터·규칙 사용 | 시뮬레이터는 레거시 데이터만 사용(`tools/dotnet/DarkLegion.Sim/RunSimulator.cs:39`) | **RA3-F020은 공식 기술 계약 위반**으로 근거 격상 |
| 문자열 | TB-17 Cards_Text 구조처럼 키로 문자열 조회 | 공식 16표에 문구 열·문구 표 없음. `GameDataLoader.cs:297`은 레거시 Cards_Text를 읽음 | **RA3-F007 근거 보강**: 기술 계약(키 조회)은 있는데 공식 데이터 스키마(RD-18)에 문구 표가 없음 |
| 이미지 | TB-19 이미지 조회 지점 하나 | 이미지 미적용 | MS-10 계약. MS-07 범위 아님 |
| 검증 | V-01~V-07 미검증 항목, DD-01~DD-10 상세 설계 인계 | V-01·V-02(글꼴·해상도), DD-09(PlayMode) | RA3-F021(TB-09·DD-09), RA3-F026(V-01·V-02·R-06) 근거 보강 |

### 38.3 TECH 결론

- 기술 아키텍처(Core 단일 원천, 판정·연출 분리, 안정 상태 저장, 입력 잠금 Core 소유)는 EXEC-03 §15의 C안 결론과 같은 방향이다. 상태 권한 결론을 뒤집는 근거는 없었다.
- TECH 계약으로 공식 근거가 생긴 기존 발견: RA3-F007(TB-17), RA3-F018(TD-07), RA3-F020(TB-12), RA3-F021(TB-09·DD-09), RA3-F026(TB-10·V-01·V-02·R-06). 우선순위는 바꾸지 않았다.
- 새로 생긴 기술 계약 변경 후보: 없음. TB-14 "SO 보존"은 레거시 2단계 삭제 전에 계약 개정이 필요하다는 점만 RA3-W03 선행 조건으로 기록한다.

## 39. RD 미분석 본문 보완 (PM-F02)

### 39.1 RD-15 카드·아군 몬스터 (2,459줄)

- 정본 범위는 1~1333줄(R3-A 시작 카드, R3-B NEC, R3-C ELE, R3-D BEA, R3-E HOL, R3-F BALANCE-PROFILE-v2, R4-A 공통 몬스터 7종, R4-B 공통 스킬 16종, R4-C 저주 5종, 1330줄 최종 승인)이다. 1334~1735줄은 R2 선별 이력, 1736~2459줄은 부록 A(r1 이력)라 정본이 아니다.
- 서술부 전체를 읽었다. 표는 스크립트로 공식 데이터와 대조했다.
  - 클래스·유형별 수량: 클래스마다 몬스터 카드 19(일반 15 + TOP 3 + 시작 1), 스킬 17(NEC·ELE·BEA 일반 8 + 기믹 8 + 시작 1, HOL 일반 8 + 회복 4 + 부활 4 + 시작 1). ELE는 융합 결과 카드 7을 더해 몬스터 카드 26. 공통 몬스터 카드 7, 공통 스킬 19(16 + 공통 시작 3), 저주 5 → **카드 182**. 몬스터 정의는 클래스 일반 19×4 + BEA 진화 7 + ELE 융합 7 + 공통 7 + NEC 토큰 3 = **100**. RD-15 "182카드·100몬스터"와 일치.
  - 능력치 표(HP/ATK/DEF) 114행 비교: 100행 일치. 남은 14행은 스크립트 오인식이다(진화 표 첫 열이 원본 이름이라 생긴 7건, F-8 "변경 전" 값 4건과 묶음 이름 3건). 실제 불일치는 0건이다.
  - 공통 몬스터 7종(G01·G09·G10·G11·G12·G25·G26)의 ID·능력치 모두 일치.
- 의미 확인: 시작 HP 80, Crystal 3, 시작 손패 5, 시작 덱 10장(몬스터 5 + 전용 스킬 2 + 공통 스킬 3). 카드 강화·레벨은 정의에 없음(RD-18 §5 "희귀도, 강화, 카드 레벨, PP는 필수 필드 아님"). 강화 제거 계약은 데이터 쪽에서 지켜짐. 제품 UI에는 휴식 강화 분기가 남아 있다(`RestScreenView.cs:145 PickingUpgrade`, RA3-F024 기존 근거와 같음).
- 밸런스: BALANCE-PROFILE-v2는 "정적 참고 범위"이고 실제 승률·밸런스는 미검증이라고 문서 스스로 적는다. RD-21 DL-HBE v1로 이관. EXEC-04도 밸런스는 판정하지 않는다.

### 39.2 RD-16 적·정예·보스

- 적 25종 능력치가 데이터와 일치(B1 28/3/1 … B5 50/5/1).
- §5 편성표: 일반·정예 전투의 동시·전체 적은 **설계상 최대 4기**다. "전투당 10마리"는 생성 예산 상한이지 표시 용량이 아니다. → **RA3-F019의 "F04 최대 10은 데이터상 미사용" 문구는 설계 오해**다. 정정 내용은 §44.2.
- 정예 행동 단계(DR-03), L4 Vulnerable + 성전 압박 층 디버프, B4 처형 3·6·9단계, B5 HP 25 이하 2페이즈 광역.
- 보스 단계·처형 위험·페이즈 표시는 RD-20에 위임되어 있다. 현재 UI에는 레거시 `IntentLabel`과 "처형 오라 n턴"(`BattleScreenView.cs:615~616`)만 있다 → RA3-F040(§44.1).

### 39.3 RD-17 유물

- 12종, 클래스 무관, 보스 유물은 층 자격으로 거름(PACKAGE-04, `RelicDef.eligibleFloors`).
- N08 상점 봉인은 공식 상점(`ShopRefreshFree`, 방문당 1회)이 있어야 동작 → RA-F02와 연결.
- 유물 라운드·전투·방문 사용 기록은 저장되어야 하고 복원 때 다시 발동하면 안 된다(RD-19). 레거시 v2 저장에는 이 기록이 없다 → RA-F03 근거 보강.
- 남은 한도 표시는 RD-20 몫인데 UI에 없다 → RA3-F040.

### 39.4 RD-18 데이터 구조·검증 (1,264줄) + 부록 (562줄)

- 서술부 전체를 읽었다(§1~§16). 주요 계약: Excel이 편집 원본이고 JSON은 변환 결과이며 Core는 JSON을 직접 읽는다(§2, TB-11·TB-12). 레거시 행 자동 이전 금지, 검증 오류가 있으면 새 런 시작 금지(§2·§11), 16개 논리 테이블, 정식 ID 규칙(§4), 로딩 실패는 자동 보정 없이 fail-closed(§11), DLCF1 지문(§11), 노드 버프·피의 제단(§7·§8), 편성 25행 = RD-16 §5(§9), 도메인별 Staging(§16).
- 부록 ID 등록표 대조(스크립트): 카탈로그 ID 644개 **전부** RD-18 본문 또는 부록에 등록되어 있다. 부록에만 있고 카탈로그에 없는 ID는 `RD15_C_G20·G21·G24` 3개뿐이며, 본문 §3이 "카드가 아닌 보류 ID"로 명시한다. 부록에 없는 91개(몬스터 특성 EffectDef 등)는 본문 §6.x 표에 등록되어 있다. 불일치 없음.
- §6.15(IMP-087 적·보스 런타임)·§6.17(IMP-044·088~091 효과 런타임 195종 책임표): 모두 완료 Issue(#207·#347 등)로 닫혔다. 데이터의 "실행 가능성"은 Core 기준으로 담당이 모두 배정됐고 제품(Unity) 경로 연결은 R1에 묶여 있다.
- §13 RD-20 인계: 표시 이름, 노드 버프 효과·중첩·잔여 기간, 제단 HP 8과 HP 8 미만 비활성, HP가 8이면 그 선택이 패배라는 표시, 남은 한도, 예고 → UI 미구현은 RA3-F040.
- 참조 무결성 PASS는 밸런스나 런타임 정상 동작을 뜻하지 않는다(지시서 11.1). 이번에도 그렇게 해석하지 않았다.

### 39.5 RD-20 나머지 (UI 상세 설계)

| 계약 | 내용 | 현재 코드 | 판정 |
|---|---|---|---|
| §5.1 | 위 적 4칸, 아래 아군 4칸, 보스는 별도 영역 | 좌우 한 줄 배치, 보스 없음 | RA3-F013(정본 충돌)·RA-F04 유지. 사용자 확정 "가로형 전장 A안"과 RD-20 §5.1 배치가 다르므로 REVISION-DESIGN-01에서 RD-20 개정 필요(기존 RA3-W07) |
| §7.1 | 개별 즉시 공격: 1공격 = 1 JU, 공격 사이 카드 사용 자유(F17). 남은 공격이 있어도 턴 종료 허용(RD05-R05) | 턴 종료 시 일괄 공격(`TurnFlow.cs:66~81`) | **공식 계약 존재**. UD-01의 개별 공격·공격 없는 턴 종료는 결정 사항이 아님(§46) |
| §7.1 단축키 | Space / 1~0 / Esc / D. 이전 S/F 삭제 | `BattleScreenView.cs:167~168`에 `S → OpenSacrifice()`, `F → OpenFusion()` 남음 | RA3-F024(폐기 기능 잔존) 근거 추가 |
| 속도·스킵 | 1x / 1.5x / 2x, 스킵(표시만) | 없음 | MS-10 연출 몫(PM-F09). MS-07 제외 |
| §4.1·§11.3 | 타이틀에서 레거시 v1/v2/MetaSave는 보존하되 읽지 않는다는 안내 | 없음 | **UD-07 안내 UX는 공식 계약 존재**(§46) |
| UI6-2 | 진행 중 런이 있으면 새 런 비활성 | 교체 확인 후 덮어씀(`RunMapView.cs:405~410, 490~492`) | RA3-F027이 공식 UI 계약 위반임을 확인 |
| PNL-01 | 읽기 전용 프로필·업적 패널 | 없음 | RA3-F039 |
| §11.2 POP-01 | 저장 실패 7가지 버튼 매트릭스(재시도 등) | 일반 오류 문구(`RunMapView.cs:561~564`)와 상태 문구(`:372,387`)만 | RA3-F039 |
| OVL-01~03 | 층 이동 전환·정산 대기/재개·저장 진행 차단 오버레이 | 없음 | RA3-F039 |
| §12 | 상태 14 × 입력 6 입력 매트릭스 | 화면별 부분 잠금 | #234 범위(기존) |
| POP-03 | 설정: 음량, 16:9, 속도, 색약 모드 | 표시 모드·해상도·수직 동기만(`RunMapView.cs:161~191`) | RA3-F039(음량·속도는 MS-10·11 단계에서 연결, 설정 틀과 색약 모드는 MS-07) |
| §13 | 문구 누락 시 `[MISSING:key]` | 키 기반 문구 없음 | RA3-F007 |
| §16.2 | DEFERRED 14건 | — | 기존 DEFER 유지 |

### 39.6 RD-21 밸런스 평가·검증

- DL-HBE v1: 수식 17개, 게이트 5개, DEC-01~07, PACKAGE-01~05. 클래스 승률 잠정 목표 30~45%(DEC-06), 봇 3종(BOT-TEMPO·SURVIVE·SYNERGY), 권고 60,000런, 이벤트 8종 정의, 랜덤 맵은 Post-MVP(§1.2).
- 봇 3종은 "소환·클래스 기믹" 중심이고 마법·함정 전략 정책은 없다. 사용자 확정 "자유 덱빌딩 C안(소환·마법·함정·혼합 검토)"을 측정하려면 전략 축이 RD-21에 추가되어야 한다(RA3-F011·F012 근거 보강, §45의 #251 권장 처리 정정).
- §20.1 기존 테스트 교체 대상: 3칸 전장, Command/Resolve, 30턴 제한, 카드 강화, 소모품, 메타 재화, 영구 융합 → IMP-065(#258) "레거시 테스트" 범위에 이미 있음. 새 발견 없음.
- 패키지 수치 대조(스크립트, 모두 일치): G19 DefAdd 2, G18 아군 전체 Shield 3, G15 PreSelectedSequence Bind 1 + Shield 2, G05 AllyAtkAdd 2 NextRoundEnd, G16 Weak 2, G13 Damage 2 + 생존 시 Burn 1, ELE_NM02·BEA_NM02·HOL_NM01 HP 6.
- G13은 "보스 본체 포함" 대상이다. UI는 보스를 대상으로 고를 수 없다 → RA-F04 근거 추가. G13·G15는 두 대상 사전 선택(PreSelectedSequence) → RA3-F006 확인.

### 39.7 RD-02(입력 잠금·복구), RD-11(맵·층) 전문

- RD-02: 버튼·키보드·선택 UI는 한 세션 진입점을 통과한다(§1·§5). Core가 정착 스냅숏의 유일한 기준이고, 런은 덱·유물·런 능력치·지속 효과를, 전투는 전장·대기·전투 한정 상태를 소유한다(§3). 이 소유 구분은 §43 권한표의 공식 근거다.
- RD-11: 런 시작 때 5층 전체 그래프(노드 유형·ID·후속 참조)를 한 번 생성·검증해 보관한다(§3 M01). 중간 휴식은 9칸 안에서 무작위 배치(§2). 노드 상태 잠김→진입 가능→진행 중→완료(§4 P01). 층 이동 9단계(§7 F01). 가변·분기 맵(X27)은 후속 범위(§11). → v4 맵 DTO의 선형 축약(RA3-F018)은 RD-11 "노드 ID·후속 참조" 계약보다 좁다는 점을 다시 확인.

### 39.8 RD-00~14 나머지 (남은 제한)

RD-00·01·03·04·05·06·07·08·09·10·12·13·14는 EXEC-03에서 목차 전체와 일부 절(RD-04 §9·§11, RD-05 §4, RD-07 §6, RD-12 일부)을 읽었고, EXEC-04는 지시서 8.1~8.4 주제를 RD-15~21 본문 쪽에서 대조했다. 이 13개 문서의 서술 전문(약 30만 바이트)은 이번 실행에서도 다 읽지 않았다. 해당 규칙은 MS-01~06 완료 Issue로 Core에 구현·테스트된 영역이어서 상태 권한 결론에 주는 영향은 작다고 보지만, **전문 분석 완료로 세지 않는다**(V12 PARTIAL 유지, §51).

> **[EXEC-05 보완]** 이 13개 문서의 전문 분석은 EXEC-05에서 완료했다(§56~§57). 위 문단은 EXEC-04 당시 기록으로 보존한다.

### 39.9 지시서 8.1~8.4 주제별 대조 결과

구분: 【공식】 공식 설계에 있음 / 【사용자】 사용자 확정 수정 방향 / 【PM】 PM 제안 / 【미확정】

| 주제 | 결과 |
|---|---|
| 플레이어 본체·보스 본체 | 【공식】 보스 본체는 슬롯 밖 독립 개체(RD-04, RD-16, RD-18 §9). 【사용자】 플레이어·보스 독립 표현. 코드: 보스는 Core에 있고 UI에 없음(RA-F04), 플레이어 본체 표시 없음(RA3-F014) |
| 공격 가능 대상·개별 공격·턴 종료 | 【공식】 RD-20 §7.1, RD05-R05. 【미확정】 전체 자동 공격 버튼(UD-01 잔여) |
| 반격·소환 라운드 제한·사망·승패 | 【공식】 RD-05·RD-15 공통 계약. Core 구현(승리 = 보스 본체 사망 또는 일반 적 전멸·대기열 0, `BattleContext.cs:2380~2403`) |
| 카드 유형·저주·조건부 효과 | 【공식】 Monster 90 / Skill 87 / Curse 5. 강화·레벨 없음 |
| 함정 | 【사용자】 함정 전략 검토. 【공식】 없음. 【미확정】 UD-02 |
| 클래스 기믹(NEC 희생, ELE 원소·융합, BEA 진화, HOL 회복·부활) | 【공식】 RD-15 R3-B~E. Core 구현. UI 다단 입력 미지원(RA3-F005·F006) |
| 맵·보상·상점·이벤트·휴식·층 이동·보스 진행 | 【공식】 RD-11·12·16·17·18. Core 공식 흐름 있음, 제품 경로 레거시(R1) |
| 저장·정산·프로필·해금 | 【공식】 RD-13·19·20. 제품 경로 레거시(RA-F03, RA3-F010) |
| 도감·통계·튜토리얼 | 【공식】 PNL-01 읽기 전용 프로필·업적 패널. 도감은 공식 설계에 없음. 【미확정】 UD-06 잔여 |
| 전장 배치 | 【공식】 RD-20 §5.1 위아래 배치. 【사용자】 가로형 A안. → 공식 문서 개정 필요(RA3-F013, RA3-W07) |
| 애니메이션·사운드·속도·스킵 | 【공식】 RD-20(표시만). 【사용자】 MS-10·11로 분리. MS-07 제외 |
| 임시 UI와 최종 리소스 분리 | 【공식】 TB-19 이미지 조회 지점 하나, TD-09. 【사용자】 MS-07은 이미지 적용 전 UI |

## 40. RP·IP·요구사항 추적 보완 (PM-F03)

### 40.1 RP

- RP-01~05 서술부와 RP-06 서술부를 읽었다. RP-06이 최종 확정 기획(114개 항목, 사용자 승인 2026-12-03, 기획 OPEN 0건)이며 RP-01~05와 다르면 RP-06이 우선한다.
- 새로 확인한 점: RP-06 F84 개정 — 초판의 "45노드 고정 규칙 제거"는 후속 개발 범위로 옮겨졌다. 즉 **가변·분기 맵 자체는 승인된 후속 범위**이고 최신 사용자 확정에서 MS-09로 들어왔다. 설계 변수만 미확정(UD-05).
- RP-04 §8 P01~P07(게임 종료)은 RP-06 §2.5에서 10건 모두 CONFIRMED.
- RP-00(색인, 177줄)은 본문 표 위주라 부분 분석으로 남긴다.

### 40.2 IP-03·IP-08 전문

- IP-03: 작업 목록은 `work-items.json`이 원본이고 IP-03 본문은 표다. 서술부의 새 정보는 하나다: **DESIGN-UI-01(#131)은 "UI-REV01~12의 변경 후보를 별도 설계로 검토하며 제품 진척률과 Milestone에서 제외, 현재 동작 계약은 RD-20"**(IP-03 201~203줄). 기존 판단(§26.3)과 일치.
- IP-08 승인 이력의 핵심:
  - 08B-06: 등록 133건, 제품 연결 288, 외부 25(승인 ZIP). 이후 승인으로 IMP-082·084~091 등이 추가되어 현재 제품 141, 제품 연결 325, 외부 25, 전체 350(IP-08 2026-12-19 기록).
  - 승인 ZIP 검증 결과: 채팅 기록 27/27 PASS, ZIP 안 기록 26 PASS·0 FAIL. 27번째 미확인(`baseline-manifest.json` limitations와 같음).
  - **2026-12-17 H05(AUDIT-04 AR-01)**: 공식 보상·상점 흐름 연결과 보상·상점의 공식 저장 경계 호출은 IMP-056A(#243), 공식 저장·복원·프로필 서비스 연결과 저장 오류·재시도·입력 잠금은 IMP-057B(#246), 실제 전체 플레이·저장·정산 검증은 IMP-068(#261). 이벤트·휴식의 공식 연결은 H05에 없다.
  - **2026-12-19 RC-UI01·RC-UI02 확정**: Core 읽기 모델 단방향 바인딩·스냅숏 권위 검증과 화면 생명주기 구독 해제·새 세션 초기화. 주 구현·직접 검증 IMP-050A(#233), MS-07 통합 검증 IMP-059A(#247), MS-09 최종 Unity 통합 검증 IMP-067(#260). 나머지 RC 52건 UNRESOLVED. 당시 공식 진척률 92/141(65.25%), MS-07 0/35.
  - 진척률 차이 설명: #233은 2026-12-20 05:01(UTC)에 닫혔다(EXEC-01 시점 Issue 덤프). IP-08의 92/141은 12-19 시점 기록이고, 기준 develop 트리에 이후 갱신 기록이 없다. 그래서 GitHub 기준 완료 93과 문서 기록 92가 다르다. 데이터 오류가 아니라 기록 시점 차이다.
- IP 관점 정리:

| 항목 | 공식 근거 | 확인 결과 |
|---|---|---|
| 계획의 권위 | IP-00, 승인 ZIP(08B-06), 이후 IP-08 승인 | `work-items.json`이 작업 원본 |
| 작업 ID | IMP ID 고유, Issue 번호는 생성 후 연결(IP-03) | 141 + DESIGN-UI-01 1 |
| 완료 판정 | IP-06 게이트, 마일스톤 close_gate("유효 Issue 완료, 단계 통합 검증·필수 CI, 차단 결함 해소, PM PASS, 사용자 승인") | MS-01~06 완료 이력 보존 |
| 선행 | `product-dependencies.csv` 325 | §41.3 |
| Ready | RDY-01~14(operating-rules), `pending-ready-checks.json` | 142건 모두 PENDING, ready 0 |
| 검증 책임 | `duplicate-responsibility.json`, `rc-mapping.json` | §41.4 |
| HOLD | Issue·PR 기록(#384·#386) | 변경 없음 |
| 예외 승인 | IP-08 개별 승인 기록 | H05, RC-UI01/02 등 |
| 분할·변경 | IP-03 "변경 절차": 범위·완료 조건·의존성·시험 계약 검토 후 사용자 승인 | 이번 실행은 제안만 함 |
| 완료 작업 수정 | 완료 Issue는 다시 열지 않고 후속 작업으로 처리(기존 관례, §25) | 유지 |
| 문서·GitHub 정합 | 진척 92(문서) vs 93(GitHub) | 기록 시점 차이(위) |

### 40.3 요구사항 추적성 분류 (후보를 승인으로 올리지 않음)

| 분류 | 수 | 근거 |
|---|---|---|
| 공식적으로 확정된 F→IMP 연결 (`imp` 필드) | **0** / 114 | `rp-traceability.json` 모든 행 `imp: []` |
| 검증된 테스트 연결 (`verified_tests`) | **0** / 114 | 모든 행 비어 있음 |
| 승인 범위 연결 (`APPROVED_SCOPE_LINKS`, IMP 없음) | 2 | F83 소비형 아이템, F110 중립 범위(`NOT_APPLICABLE`) |
| 후보 연결 (`primary_imp_candidate` 있음) | 112 | `trace_status: CANDIDATE` |
| 코드상 확인 가능한 연결(Core) | EXEC-03 §6.2 기준 Core ✔ 대다수 | 후보 IMP의 종료 상태와 코드 존재로 판단. 공식 연결로 승격하지 않음 |
| 제품(Unity) 연결 판정 | ✔ 13 · △ 26 · ✖ 25 · ? 18 · — 32 | EXEC-03 §6.3, 변경 없음 |
| 검증되지 않은 연결 | 114 전부(실행 검증 0) | `verified_tests` 0, 이번 실행도 테스트 미실행 |
| 수정안 때문에 바뀌어야 하는 연결 | F04(동시 4·예산 10 표기 해석, §44.2), F10·F11·F16(보스 본체 표시 → #237·#238), F84·F85(분기 맵 → MS-09 새 작업), F57·F73·F82(이벤트 공식 연결 → #244 + 조정자), F97(저장 → #246) | 재편 때 후보 연결 갱신 필요 |
| 추가 추적 관계가 필요한 영역 | 함정(RP-06에 없음, 사용자 최신 확정), 마법 전략 정책, 공식 문구 표, RD-20 오버레이(POP-01·OVL·PNL-01) | 요구사항 ID 자체가 없거나 IMP 후보가 없음 |

`integration_review_imp`는 114행 모두 IMP-069다. 이것도 후보 표시이며 승인 연결이 아니다.

## 41. 구현 계획 데이터 전수 분석 (PM-F04)

### 41.1 파일 인벤토리 (`docs/implementation/data/`, 11개)

지시서가 적은 `*.csv` 이름과 달리 실제 파일은 대부분 JSON이다(CSV는 `product-dependencies.csv` 하나). EXEC-03 RA3-F022에 이미 기록한 내용이다.

| 파일 | 크기 | 핵심 내용 | EXEC-03 | EXEC-04 |
|---|---|---|---|---|
| `work-items.json` | 185,857 B | 142행(제품 141 + DESIGN-UI-01), `max_parallel_implementation: 2` | 분석 | 재사용 + 병행 값 확인 |
| `milestones.json` | 13,654 B | **MS-01~MS-09 9개만** 정의, 마일스톤별 작업·선행·통합 증거·종료 게이트 | 부분 | 전수 |
| `product-dependencies.csv` | 4,430 B | 141행, 선행 325개 | 분석 | 재확인 |
| `external-dependencies.json` | 2,545 B | 외부 차단 25개(모두 DESIGN-UI-01), 제거 1(IMP-058B) | 분석 | 재확인 |
| `pending-ready-checks.json` | 61,723 B | 142건 PENDING, ready 0, `rc_contracts_pending: 54` | 분석 | 요약값 확인 |
| `rp-traceability.json` | 495,097 B | 114행 후보 연결 | 분석 | §40.3 분류 |
| `baseline-manifest.json` | 12,157 B | 승인 ZIP 이름·해시, 기준 수량, `approved_rc_contracts: [RC-UI01, RC-UI02]`, 제한 2건 | 부분 | 전수 |
| `duplicate-responsibility.json` | 13,323 B | 테스트 23개에 대한 복수 책임 배정 | **미분석** | 전수 |
| `rc-mapping.json` | 107,685 B | RC 54건: CONFIRMED 2, UNRESOLVED 52 | **미분석** | 전수 |
| `historical-test-mapping.json` | 1,129,345 B | 역사 테스트 447건 매핑 | **미분석** | 스크립트 요약 |
| `operating-rules.json` | 45,997 B | 운영 규칙 59개, PM 정책 214개 대조 | **미분석** | 전수(스크립트) |

### 41.2 기준 수량 재확인

| 항목 | `baseline-manifest.json` | 실제 파일 | 결과 |
|---|---|---|---|
| 제품 작업 | 141 | `work-items.json` 제품 141 | 일치 |
| 마일스톤별 | MS-01 16·02 12·03 15·04 15·05 27·06 7·07 35·08 8·09 6 | 같음 | 일치 |
| Priority | P1 81 · P2 61 | (142행 기준) | 일치 |
| Size | S 6 · M 128 · L 8 | — | 일치 |
| 제품 선행 | 325 | CSV 실측 325, 미등록 선행 0, 중복 0 | 일치 |
| 외부 선행 | 25 | `edges` 25 | 일치 |
| `external-dependencies.json` 요약 필드 | — | `product_edge_count 288`, `combined_edge_count 313` | **불일치**(08B-06 당시 값이 남음, RA3-F022 기존) |
| RP | 114 | 114 | 일치 |
| 역사 매핑 | VERIFIED 7 · CANDIDATE 440 · UNRESOLVED 54 | 항목 447(V 7 + C 440), 미확보 원문 54 | 일치 |
| RC | 54 | 54 (CONFIRMED 2 + UNRESOLVED 52) | 일치 |
| `rc-mapping.json` 요약 필드 | — | `approved_contracts: 0`, `requiring_original_or_approved_redefinition: 54` | **불일치**(실제 CONFIRMED 2). RA3-F022 근거 추가 |
| `pending-ready-checks.json` 요약 필드 | — | `rc_contracts_pending: 54` | **불일치**(실제 미확정 52). RA3-F022 근거 추가 |
| 중복 책임 | 유지 41 · 신규 11 | 유지 41, 신규 11, 제거 6, 이전 47 | 일치 |
| 운영 규칙 | 59 / PM 정책 214 | 59 / 214 | 일치 |
| 완료·미완료 | — | GitHub 기준 완료 93 / 미완료 48 (EXEC-03 §25) | 일치. IP-08 기록 92는 12-19 시점(§40.2) |

`tools/check_implementation_plan.py`는 위 요약 필드 3개(288/313, `approved_contracts`, `rc_contracts_pending`)를 검사하지 않는다(`product_edge_count` 등 검색 결과 0건). 그래서 CI가 통과해도 요약값이 낡을 수 있다. 실제 판정에는 상세 행(엣지 목록, 항목별 `mapping_status`)을 써야 한다.

### 41.3 의존성 그래프 재검사

| 검사 | 결과 |
|---|---|
| 순환 | 없음(DFS, 141 노드·325 엣지) |
| 존재하지 않는 선행 | 0 |
| 중복 선행 | 0 |
| 뒤 마일스톤 작업이 앞 마일스톤 선행이 되는 경우 | 1건: IMP-016A(MS-02) ← IMP-026A(MS-03). `milestones.json` MS-02 `prerequisite_work_items`에 IMP-026A가 명시되어 있어 의도된 교차 선행. 둘 다 완료라 지금 영향 없음 |
| 공식 런 저장 경계 순서 | IMP-056A(#243)·IMP-056B(#244)·IMP-051(#236)·IMP-055(#242)는 IMP-057B(#246)를 선행으로 갖지 않는다. H05가 #243에 "공식 저장 경계 호출"을, #246에 "저장·복원 서비스 연결"을 나눠 배정했으므로, 계획대로 진행하면 #243이 #246보다 먼저 공식 저장 경계를 쓰는 순서가 가능하다 → 저장 권한이 잠시 둘이 되는 순서를 계획이 막지 않는다(§43.3, RA3-W18 범위에 추가) |
| MS-07 기능 통합(IMP-059A)의 선행 | 25개 중 이미지·음향(IMP-058*) 17개 + IMP-080. EXEC-03 §26.2와 같음 |

### 41.4 미분석이던 4개 파일 분석

**`duplicate-responsibility.json` (DUP-01~07)**
- 테스트 참조 23개에 작업 2~4개가 함께 배정되어 있다(2개 18건, 3개 4건, 4개 1건). 책임 유형: PRIMARY_IMPLEMENTATION 22, DATA_VALIDATION 13, REGRESSION_VERIFICATION 10, SHARED_CONTRACT 6, INTEGRATION_VERIFICATION 1.
- 모든 배정의 `ready_test_scope`가 PENDING이고 `actual_tests_run: false`다. DUP-05 "구체적인 필수 테스트 범위는 Ready 전 확정".
- 판단: 중복은 "구현 1 + 검증 n" 구조로 의도된 것이다. 문제 되는 중복은 없다. 단, 통합 검증 책임이 IMP-059A·059B·067·068·069에 퍼져 있는 점(EXEC-03 §26.2 "QA 책임 중복")은 MS-08/MS-12 재편 때 정리 대상이다.

**`rc-mapping.json`**
- RC 54건 중 CONFIRMED 2(RC-UI01·RC-UI02, `original_contract: null` 유지, 역사 원문 복구가 아니라 새 확정 계약), UNRESOLVED 52.
- 미해결 사유: 번호별 승인 원본 미확보. 예) RC-PLAN01은 RD-00 §14.2 참조만 있고 담당 없음. SAVE16 별칭(RC-SAVE-16 ↔ RC-SAVE16)은 `alias_equivalence: UNRESOLVED`.
- 운영 규칙 RC-08·RDY-06: 관련 Issue Ready 전에 해당 RC 계약 확정·승인 필요. → MS-07 Issue 대부분(UI RC 32건 중 30건 미확정)이 Ready 전에 RC 확정을 거쳐야 한다. Ready 경로의 실제 선행 작업이다.

**`historical-test-mapping.json`**
- 08B-03 기준 501, 실제 원본 447건 매핑(VERIFIED 7, CANDIDATE 440), 미확보 원문 54(RD-00 식별 행 4, SAVE R1 원문 18, UI R1 원문 32 중 최종 해소 2). 연결 없는 원본 188. `original_449_identity: UNRESOLVED`. 실제 테스트 실행 없음.
- 운영 규칙 HIST-01~08: 원문만 있는 사례는 해당 Issue Ready 전에 담당 검토. CANDIDATE 440은 승인 연결이 아니다.

**`operating-rules.json`**
- 규칙 59개, 각 규칙에 PM 정책 조항(P101·P111·P118·P147·P151·P157 등) 대조가 붙어 있다.
- Ready 규칙 RDY-01~14: 계획·Issue 범위 일치, 선행 Done, 외부 설계 차단 해소, RC 계약 확정, 동시 작업 충돌 확인(RDY-12), PM 적격 판정(RDY-13), 사용자 Ready 승인(RDY-14).
- BL-05: Milestone 배정 확정, DESIGN-UI-01 예외.
- 동시 작업: 규칙 파일 자체에는 숫자 상한이 없다. 숫자 상한은 IP-00 51줄 "최대 동시 구현 2", IP-04 25줄 "최대 동시 제품 구현은 2개", `work-items.json` `max_parallel_implementation: 2`에 있다. → PM 지시서의 "현재 운영 원칙은 단일 작업 실행"과 공식 계획 문서가 다르다(RA3-F041).

### 41.5 마일스톤 데이터와 사용자 확정 구조의 차이

- 공식 `milestones.json`은 MS-01~MS-09만 있고, MS-07 "UI·아트·연출", MS-08 "시뮬레이터·밸런스", MS-09 "통합 QA·빌드"다.
- 사용자 확정 구조(지시서 16.1)는 MS-07 이미지 전 UI, MS-08 집중 기능 테스트·중간 밸런스, MS-09 랜덤 분기 맵, MS-10 이미지·애니메이션, MS-11 사운드·BGM, MS-12 최종 QA다.
- 따라서 공식 데이터의 MS-08(시뮬·밸런스)은 새 MS-08로 대체로 이어지지만, 공식 MS-09(통합 QA·빌드 6건)는 새 MS-12로 가야 하고, 새 MS-09(랜덤 맵)·MS-10·MS-11은 공식 데이터에 없다. EXEC-03 §33 "이름 충돌 주의"와 같은 결론이다. 수정안 적용 시 영향은 §47.3.
- 공식 MS 종료 게이트는 모두 "유효 Issue 완료, 단계 통합 검증 및 필수 CI 통과, 차단 결함 해소, PM PASS 및 사용자 승인 후 종료 기록"이다.

## 42. Core·기술 보완과 CI 분석 (PM-F05, 지시서 §17)

### 42.1 새로 확인한 코드 경로 (이미 충분히 본 경로는 다시 보지 않음)

| 경로 | 확인 내용 | 결과 |
|---|---|---|
| 보스 승리 조건 | `BattleContext.cs:2380~2403`: 승리 = 보스 본체 사망 또는 일반 적 전멸·대기열 0. `:1214, :2093` 보스 사망 처리 | Core는 계약대로. RA-F04는 UI 문제 |
| 보스 대상 지정 | UI 스냅숏·화면에 보스 참조 0(EXEC-03 §11). RD-21 G13은 보스 본체 대상 가능 | 스킬로 보스를 칠 수 없음. 일괄 공격은 하수인이 없을 때만 보스에 닿음 |
| 사건 목록 소비 | UI에서 `IBattleEventSink`·`RecordingBattleEventSink`·`JudgmentEventBatch` 참조 0 | 연출·기능 로그 기반은 Core에만 있음(RA3-W09) |
| 글꼴 | `TMP_Text`·`TextMeshPro` 0 | TB-10 미이행(#235) |
| 턴 상한 | `BattleLimits.MaxTurnCount = MeasurementTurnGuard` | 30턴 패배 없음, F26과 일치 |
| 표시 계약 | `BattleScreenView.cs:615~616` `IntentLabel`·처형 오라, `RestScreenView.cs:145 PickingUpgrade`, `ShopScreenView.cs:72` 소모품 표시 | 보스 단계·유물 한도·노드 버프 잔여 기간 표시 없음(RA3-F040), 강화·소모품 잔존(RA3-F024) |
| 단축키 | `BattleScreenView.cs:167~168` S·F 키 | RD-20 §7.1 위반(RA3-F024) |
| 설정 | `RunMapView.cs:161~191` 표시 모드·해상도·수직 동기 | POP-03 일부만(RA3-F039) |
| 저장 오류 | `RunMapView.cs:561~564` 일반 오류 문구, `:372,387` 상태 문구 | POP-01·OVL 없음(RA3-F039) |

RA-F04 우선순위 검토(지시서 14.3): Core 승리 조건은 정상이고, 하수인을 모두 잡으면 일괄 공격이 보스를 칠 수 있으므로 정적으로 "진행 불가"가 확정되지는 않는다. 반면 B3·B5처럼 하수인을 계속 소환하는 패턴에서는 보스에 닿지 못할 수 있고, 보스 HP·예고가 안 보여 판단이 불가능하다. 실제 GUI 관찰 근거는 이번에 새로 얻지 못했다. **P1 유지(정적 근거, Player 재현 아님)**.

### 42.2 데이터 의미·실행 가능성 (참조 무결성 재검사는 하지 않음)

- 공식 효과 195종은 RD-18 §6.17 표에 주 구현 책임이 하나씩 있고, 담당 작업(IMP-044·087·088~091)은 모두 닫혔다. Core 기준으로 실행 가능하다.
- 제품 경로에서 실제 실행되는지는 R1(레거시 런 진행)과 R3(UI가 다단 입력을 넘기지 않음) 때문에 보장되지 않는다(RA3-F001·F006, 기존).
- 공식 데이터에 문구 열이 없다(RA3-F007). TB-17 키 조회 계약과 RD-20 §13 `[MISSING:key]` 계약이 모두 문구 키를 전제하므로, 문구 표는 공식 스키마(RD-18) 개정 대상이다.

### 42.3 CI·검증 체계 분석 (지시서 §17)

| 대상 | 현재 검사 | 판단 |
|---|---|---|
| 레거시 설계(`docs/design`) | `check_design.py` R1~R16. 예: R1 보스 기대값 1~5층 HP 47·59·73·87·101(`tools/check_design.py:28~29`, `01` §7 D-05·D-09), R16 UI 슬롯 "아군 ×3, 적 ×5"(`:603~605`) | **레거시 설계 문서와 레거시 데이터(xlsx·DesignData)끼리의 정합 검사**다. 공식 데이터(보스 HP 28~50)와 비교하지 않으므로 "공식 데이터가 CI에 실패하는" 계약 불일치는 아니다. 두 데이터 체계가 따로 검사되고 있는 것이다 |
| 공식 데이터 | `check_design.py` R17 `r17_official_catalog`(`:608~730`): 레거시 DesignData `--check`, `DarkLegion.CatalogCheck` 게이트(환경 변수가 없으면 development 모드), OfficialCatalog JSON ↔ `OfficialCatalog.xlsx` 일치 검사(`official_catalog_excel_check.py`) | **공식 데이터는 CI에서 검사되고 있다**. EXEC-03 §20의 "공식 카탈로그는 내보내기 왕복과 dotnet 테스트로만 확인"은 R17 게이트를 빠뜨린 서술이라 정정한다(§53.2) |
| 공식 설계(RP/RD) 기대값 | 없음 | RP/RD 수치·규칙을 공식 데이터와 대조하는 CI 검사가 없다. 레거시 `01` §7만 "정본 기대값"으로 검사된다 → **공식 설계 검증 누락 + 정본 지정 충돌(거버넌스)**. RA3-F017의 성격을 이렇게 명확히 한다(P1 유지) |
| 공식 구현 계획 | `check_implementation_plan.py`(같은 design 잡) | 상세 행은 검사, 요약 필드 3개는 미검사(§41.2) |
| Core | `core` 잡 `dotnet test DarkLegion.Core.Tests --filter "Category!=LegacyBotRegression"` | 공식 Core 규칙 회귀. 제품(Unity) 경로는 덮지 않음 |
| Unity EditMode·PlayMode | CI 없음. PlayMode 8개는 모두 레거시 경로로 시작(RA3-F021) | 공식 제품 경로 자동 검증 없음 |
| 기존 GUI QA | G01~07, EXT-01~27 계약 원문 저장소에 없음, EXT NOT RUN, M10 FAIL(RA3-F034, §21) | 보존. 이번 실행에서 상태 변경 없음 |
| 공식 런 통합 테스트 필요 범위 | §43.5의 검증 책임 15개 | RA3-W08(공식 경로 PlayMode 스모크) + IMP-068 + IMP-067 |
| 기존 테스트 유지·교체 | RD-21 §20.1: REUSE(로더·RNG·비상 중단 불변량), EXTEND(피해 공식·상태·상점·이벤트·유물), REPLACE(3칸 전장·Command/Resolve·30턴·강화·소모품·메타 재화·영구 융합) | IMP-065(#258) 범위. `LegacyBotRegression` 분류는 CI에서 제외 중 |

CI PASS를 공식 제품 전체 기능 정상으로 해석하지 않는다. 이번 실행에서 테스트·CI를 실행하지 않았다.

## 43. 공식 런 상태기계 통합 영향 완성 (PM-F06)

EXEC-03 §15(공개 API 26개 + 저장소 2개, Unity 연결 0건, 레거시 저장·이벤트·상점·메타 정산 사용, 판정 술어 불일치, 튜토리얼 플래그 고정, 프로필 정산 별도 호출)를 그대로 재사용한다. 이번 실행의 새 근거(TECH-01B, RD-02, RD-11, RD-19 §3·§9·§10, RD-20 §11, IP-08 H05·RC-UI01/02)는 C안 결론과 충돌하지 않았다. 대신 H05 때문에 RA3-W01의 책임 경계는 바뀐다(§43.3).

### 43.1 공식 상태 권한표 (15개)

"공식 계약 권한" 열은 문서 근거, "현재" 열은 코드 근거다. "동시 권위"는 공식 상태와 레거시 상태가 같은 시점에 권위 있는 데이터로 쓰이는 경로가 있는지다.

| # | 권한 | 현재 실제 권한 (코드) | 공식 계약 권한 (문서) | 동시 권위 경로 | 권장 권한 | 책임 |
|---|---|---|---|---|---|---|
| 1 | 런 생성 | `RunMapView` 시작부 + `SaveFileStore`, 진행 중 런을 교체 확인으로 덮음(`RunMapView.cs:405~410, 490~492`) | `OfficialRunCheckpointSession.TryStartNew`(진행 중 런 있으면 거부, `OfficialRunCheckpoint.cs:388~392`), RD-19 §3, RD-20 UI6-2 | 없음(공식 경로 미사용) | 세션 | W01(#246 확장 시 #246), 화면 #236 |
| 2 | 현재 노드 | `RunState` + `RunMapSession` | 세션 `TryCompleteNode`, RD-11 §4 P01~P03 | 없음 | 세션 | W01, 화면 #242 |
| 3 | 전투 상태 | `BattleContext`(`BattleScreenSession` 경유) | 같음. RD-02 §3 전투 소유 상태, RD-19 §3 전투 중간 저장 없음 | **있음**: 전투 규칙은 공식 카탈로그(`OfficialCatalog` 부착 시)를 쓰지만 전투 진입·종료 저장은 레거시 v2(`RunMapView` `SaveBattleOutcome`) | 전투 내부는 `BattleContext` 유지, 진입·종료는 세션(`TryEnterBattle`·`TryFinishBattle`) | W01, 화면 #237~#241 |
| 4 | 보상 생성·수령 | `RewardFlow`(`Rewards.cs:164` `run.OfficialCatalog != null`이면 공식 후보), 확정 저장은 레거시 | 세션 `TryGetRevealedReward`·`TryConfirmReward`, H05(IMP-056A) | **있음**: 후보는 공식, 저장·확정은 레거시 v2 | 세션 | #243(H05) |
| 5 | 상점 상태 | 레거시 `ShopFlow`(`RunMapView.cs:910`, `ShopFlow.cs:96~99,142`) | `OfficialShopFlow`, H05(IMP-056A), RD-17 N08 | 없음(레거시 단독) | 세션 | #243(H05) |
| 6 | 이벤트 상태 | 레거시 `EventFlow`(`RunMapView.cs:895`, `Events.cs:215`) | `OfficialEventFlow` + 특수 전투, RD-12 §7 | **있음**: 레거시 카드가 공식 런 덱에 들어감(RA-F01, `RunState.cs:1021` 예외) | 세션 | #244(공식 연결 조항 미배정) + W01 |
| 7 | 휴식 상태 | `RestScreenSession`(`_run.Map != null`이면 공식 휴식, `RestScreenSession.cs:109`), 레거시 강화 분기 잔존 | `OfficialRestFlow`, RD-11 §5 | **있음**: 판정은 공식, 저장은 레거시 | 세션 | #244 + W01 |
| 8 | 층 이동 | `RunProgression` | 세션 `TryCompleteNode`, RD-11 §7 F01 9단계 | 없음 | 세션 | W01 |
| 9 | 저장 | `SaveFileStore`(레거시 v2, `RunMapView.cs:623`) | `OfficialRunCheckpointStore` v4 + `OfficialProfilePersistence` v3, RD-19 §3·§9 | 없음(레거시 단독) — 단 계획상 #243이 #246보다 먼저 공식 저장 경계를 쓰면 생김(§41.3) | 세션 저장소 | #246(H05) + W01, 한 번에 전환 |
| 10 | 복원 | `RunSave` 레거시 복원, 공식 카탈로그 미부착(`AttachOfficialCatalog` 0건) | 세션 `TryResume`, DLCF1 지문, RD-19 §9·§10 | **있음**: 복원된 런은 레거시 판정, 새 런은 공식 판정(RA3-F002) | 세션 | #246(H05) + W01 |
| 11 | RNG | `RunState` RNG + `RunSave` 일부 | v4 `RngStateSnapshot`, RD-19 §6 | 없음 | v4 | #246 |
| 12 | 런 종료 | `RunMapView` + `MetaProgression` | 세션 정산 대기(SettlementPending), `TryForfeit` | 없음 | 세션 | W01, #246 |
| 13 | 프로필 정산 | `MetaSave`·`MetaProgression` | `OfficialProfilePersistence.TryFinalizeSettledRun`(IMP-048), RD-13·RD-19 §7 | 없음(레거시 단독). 세션과 프로필 정산을 묶는 상위 조정자 없음 | 조정자가 세션 정산 → 프로필 확정을 한 번에 | W01 + #246(H05 "정산 완료 처리"), 화면 #245 |
| 14 | 화면 전환 | `RunMapView`가 직접 | 세션 상태 → 화면(RC-UI01 단방향, RC-UI02 구독 해제), RD-02 §9 | 없음 | 세션 상태에 따른 화면 전환, Unity는 표시만 | W01 + #247(RC-UI01/02 통합 검증) |
| 15 | 사용자 입력 처리 | 화면별 버튼·키 처리, 일부 잠금 | 한 세션 진입점(RD-02 §1·§5), Core 상태의 입력 잠금(TD-05), RD-20 §12 매트릭스 | 없음 | 세션 명령 경계 + #234 잠금 | #234 |

동시 권위 경로는 3·4·6·7·10번 다섯 곳이다. 모두 같은 원인(R1)이다.

### 43.2 통합 방식 비교 (10개 기준)

| 기준 | A. 화면별 연결 수정 | B. 일괄 교체 | C. 공식 상태 권한 중심 단계적 통합 |
|---|---|---|---|
| 변경 범위 | 화면마다 작게, 합치면 큼 | 한 번에 큼 | 1단계(조정자·저장 경계) 중간, 이후 화면별 작게 |
| 선행 조건 | 없음 | 모든 화면 설계·RC 확정 | 1단계: #234 입력 경계, UD-09(형태) |
| 기존 코드 재사용 | 화면 높음, 레거시 Flow 계속 씀 | Core 공식 전부, 화면은 바인딩 교체 | B와 같음 |
| 레거시 상태 혼입 방지 | 낮음(동시 권위 5곳 유지) | 높음 | 1단계에서 저장·복원·판정 술어를 한 번에 바꾸므로 높음. 화면 연결 전까지 일부 화면이 레거시 Flow를 부르는 기간이 남음(이 기간은 레거시 진입 차단 또는 화면 비활성으로 막아야 함) |
| 저장·복원 일관성 | 낮음(v2·v4 혼용 위험) | 높음 | 높음(저장 경계 부분 전환 금지 조건) |
| 중간 단계 실행 가능성 | 높음 | 낮음(끝날 때까지 실행 불가) | 중간(단계마다 실행 가능, 단 미연결 화면 처리 필요) |
| 회귀 위험 | 누적 위험 큼 | 큰 PR 하나, 회귀 큼 | 중간 |
| 검증 책임 | 화면마다 혼합 경로 검증 | 한 번에 전체 스모크 | 단계마다 스모크 + 마지막 W08·IMP-068 |
| 기존 Issue 처리 영향 | #243~#246 범위만 수정 | 여러 Issue를 하나로 통합해야 함 | #246 확장 또는 신규 W01 1건 + 화면 Issue 범위 수정 |
| MS-07 착수 순서 | 화면 순서대로 | 모든 준비 후 한 번 | #234 → (#246+W01) → 화면 → 통합(§47.2) |

**결론: C안 유지.** 새 근거(TECH-01B P-01·S-01~07·TD-05, RD-02 §1·§3, RD-19 §3·§9, IP-08 H05)는 모두 "Core 단일 권한, 안정 상태 저장, 한 세션 진입점"을 요구하며 C안과 같은 방향이다.

### 43.3 RA3-W01 책임 재정리 (중복 제거)

IP-08 2026-12-17 H05가 #243·#246에 공식 연결 책임을 이미 배정했다. EXEC-03의 RA3-W01 범위(조정자, 저장 경계 v4/v3 일괄 전환, 판정 술어 단일화, 새 런 규칙, 튜토리얼)는 #246의 H05 범위(공식 저장·복원·프로필 서비스 연결, 공식 체크포인트 이어하기, 지문 반영, 정산 완료 처리, 저장 오류·재시도·입력 잠금)와 겹친다. 공식 세션(`OfficialRunCheckpointSession`)은 자기 체크포인트 저장소에 직접 저장하므로, 세션을 런 지휘부로 쓰는 순간 저장 경계도 바뀐다. 두 작업을 나누면 "저장 경계는 한 번에" 조건을 지키기 어렵다.

| 대상 | 기존 책임 (공식) | RA3-W01과의 관계 | 중복 제거 후 |
|---|---|---|---|
| #233 IMP-050A (완료) | Core·Unity 바인딩, 프리팹, RC-UI01·RC-UI02 | W01이 이 바인딩 기반 위에서 동작 | 완료 이력 유지. 재개 없음. RC-UI01/02 원칙(단방향·구독 해제)을 W01 어댑터에도 적용 |
| #234 IMP-050B (HOLD) | 입력 잠금·소유권·복구 | W01이 세션 명령 경계를 정하고 #234가 그 경계에서 잠금 구현. 공식 선행상 #234는 #246·#236·#242의 선행 | #234가 먼저. HOLD 해제 조건: 명령 경계 정의(W01 설계) 확정 |
| #236 IMP-051 | 타이틀·클래스 선택 | W01이 `TryStartNew`·`TryResume`·프로필 조회 제공 | #236은 화면(UI6-2 새 런 비활성, §4.1 레거시 안내) |
| #242 IMP-055 | 맵·노드 UI | W01이 노드 상태·`TryCompleteNode` 제공 | #242는 화면·덱 조회·노드 버프 잔여 표시 |
| #243 IMP-056A | H05: 공식 보상·상점 흐름 연결 + 공식 저장 경계 호출 | 겹침 없음(화면 단위 흐름 연결은 #243) | #243 유지. 선행에 #246(+W01) 추가 후보(§41.3) |
| #244 IMP-056B | 이벤트·휴식 UI (공식 연결 조항 없음) | 이벤트·휴식 공식 흐름 연결이 어디에도 없음 | #244에 공식 이벤트·휴식 연결 조항 추가(EXEC-03 권장 유지). 선행에 #246(+W01) 추가 후보 |
| #245 IMP-057A | 결과·프로필·해금·업적 UI | W01이 정산 → 프로필 확정 순서 보장 | #245는 화면 + PNL-01 |
| #246 IMP-057B | H05: 저장·복원·프로필 서비스 연결, 이어하기, 지문, 정산, 오류·재시도·입력 잠금 | **크게 겹침** | 아래 권장 참조 |
| #247 IMP-059A | 화면 전환·입력·재생 통합, RC-UI01/02 MS-07 통합 검증 | W01 이후 통합 | 아트·음향 선행 제거 후 기능 통합만(EXEC-03 유지) |

**권장 변경(EXEC-03 UD-09 권장 정정)**: EXEC-03은 "신규 선행 작업 1건(W01), #246은 저장·오류 화면으로 유지"를 권했다. H05 공식 배정을 확인한 뒤에는 **#246 IMP-057B를 확장해 W01 범위(런 조정자, 판정 술어 단일화, 전투 진입·종료·노드 완료·층 이동의 세션 경유, 정산 조정, 튜토리얼 플래그 전달)를 포함**하는 쪽이 공식 배정을 덜 바꾸고 중복도 없다. 신규 Issue로 분리하려면 H05의 #246 저장 부분을 새 작업으로 옮기는 공식 계획 변경(IP-08 개정)이 필요하다. 어느 쪽이든 결정은 PM·사용자 몫이며(UD-09), 이번 실행은 신규 Issue 등록 여부를 정하지 않는다. #246 확장 시 #246은 MS-07 런 흐름 작업 중 #234·#235 다음, 다른 화면보다 먼저 와야 한다.

### 43.4 저장 계약 정리

| 항목 | 공식 계약 | 근거 | 코드 | 상태 |
|---|---|---|---|---|
| 런 저장 | v4 `official_run_v4.json`, 필수 `ContentFingerprint` | RD-19 §10, `01` D-103 | `OfficialRunCheckpoint.cs:49`, `OfficialRunSave.cs:364 CurrentVersion = 4` | Core 완료, 제품 미연결 |
| 프로필 저장 | v3 `official_profile_v3.json` | RD-19, IMP-048 D01·D06 | `OfficialProfileSave.cs:76~77` | Core 완료, 제품 미연결 |
| 지문 | DLCF1, 검증된 16개 논리 테이블 전체 SHA-256 | RD-18 §11, `01` D-101·D-102 | `Imp049AContentFingerprintTests` | 불일치 시 복원 거부, 정산 대기 런도 정산하지 않고 파일 보존(D-105) |
| 저장 시점 | 자동 체크포인트, 수동 저장·복수 슬롯 없음, 판정·연출 중 저장 안 함, 전투 중간 저장 없음 | RD-19 §3, TECH-01B S-01~S-07 | 세션이 따름 | — |
| 저장 실패 | 직전 정상본 유지, 완료 확인 전 진행 입력 차단, 재시도는 같은 상태 재기록 | RD-19 §9 | `RetrySave`·`IsSaveBlocked` | UI(POP-01 7가지)는 없음 → RA3-F039 |
| 기존 저장 호환 | 레거시 RunSave v1·v2와 MetaSave는 지우지 않고 읽지도 변환하지도 않음. 이전 공식 v3 런은 미지원 저장으로 분류 | RD-19 §10, A-04, RP-04 F39, TECH-01 TD-08 | — | **공식 계약 확정**. 자동 마이그레이션 금지 |
| 사용자 안내 | 타이틀에서 레거시 저장이 보존되지만 이어갈 수 없다는 안내 | RD-20 §4.1·§11.3 | 없음 | **공식 UI 계약 존재**. 남은 것은 구현(#236·#246) |
| 분기 맵 저장 | v4 맵 DTO는 `MidRestPositions` + 방문 목록의 선형 표현(`OfficialRunSave.cs:36~44,407,827~834`). RD-11 §3·RD-19 §4는 "노드 ID·유형·후속 참조"를 요구 | RA3-F018 | — | MS-09에서 저장 구조 변경이 **필요할 가능성이 높다**. 다만 v5 도입 여부·형식은 확정하지 않는다(UD-05 설계 이후, 버전 정책은 TD-08·RD-19 §10을 따름) |

계약상 이미 정해진 것(호환 정책·안내 존재)과 아직 없는 것(실제 구현)을 나눴다. 사용자에게 다시 물을 저장 정책은 없다.

### 43.5 통합 검증 책임 (15개, 실행하지 않음)

| # | 검증 항목 | 확인할 내용 | 주 책임 | 최종 확인 |
|---|---|---|---|---|
| 1 | 공식 런 생성 | 진행 중 런이 있으면 새 런 불가, 포기·정산 후 생성 | #246(+W01)·#236 | W08 PlayMode, IMP-068 |
| 2 | 공식 상태 권한 단일화 | 판정 술어 하나, 동시 권위 경로 5곳 제거(§43.1) | #246(+W01) | W08 |
| 3 | 공식 전투 진입 | `TryEnterBattle`→`TryFinishBattle`, 비상 중단은 진입 체크포인트 복귀 | #246(+W01)·#237 | W08, IMP-067 |
| 4 | 보상 중복 방지 | 같은 보상 재수령 불가, 복원 후에도 | #243 | IMP-068 |
| 5 | 이벤트 카드 ID 무결성 | 공식 런 덱에 레거시 카드 혼입 0(RA-F01) | #244 | W08, #383 재검 |
| 6 | 상점 카드 제거 | 공식 ID 카드 제거, 치명 제거 확인 | #243 | W08 |
| 7 | 휴식 처리 | 회복·버프·정화 3기능, 강화 분기 제거 | #244 | W08 |
| 8 | 층 이동 | RD-11 §7 9단계, 완전 회복 1회 | #246(+W01) | IMP-066(자동화) |
| 9 | 저장·복원 | 안정 상태에서만 저장, 실패 시 직전 정상본 | #246 | W08, IMP-068 |
| 10 | RNG 복원 | `RngStateSnapshot` 용도별 상태 동일 | #246 | IMP-065·066 |
| 11 | 지문 검증 | 데이터 변경 시 복원 거부·파일 보존 | #246 | EditMode 기존(`Imp049A…`) + W08 |
| 12 | 승리·패배·포기 정산 | 정산 대기 → 프로필 확정 1회 | #246(+W01)·#245 | IMP-068 |
| 13 | 프로필 중복 정산 방지 | 재시도·재시작에도 영수증 1회 | #246 | `Imp048…` 기존 + IMP-068 |
| 14 | 레거시 경로 접근 차단 | 제품 경로에서 `SaveFileStore`·`EventFlow`·`ShopFlow`·`MetaProgression` 호출 0 | W03 1단계 | 정적 검사 + W08 |
| 15 | 화면 전환·입력 잠금 | RC-UI01/02, RD-20 §12 매트릭스, 연타·스킵 | #234·#247 | IMP-059A 통합, IMP-067 |

## 44. 신규 발견과 기존 발견 보정

### 44.1 신규 발견 (RA3-F039~F041)

**RA3-F039 — RD-20의 저장·정산·오류 오버레이, 설정, 프로필 패널 계약이 구현되지 않음**
- 관련 기능: 저장 실패 복구, 정산 재개, 오류 표시, 설정, 프로필·업적 조회
- 현상: 저장 실패·오류가 일반 오류 문구와 상태 문구로만 표시된다. 설정에는 표시 모드·해상도·수직 동기만 있다. 읽기 전용 프로필·업적 패널이 없다.
- 공식 계약: RD-20 §11.2 POP-01 저장 실패 7가지 버튼 매트릭스(재시도 등), OVL-01~03(층 이동 전환·정산 대기/재개·저장 진행 차단), POP-03(음량, 16:9, 속도, 색약 모드), PNL-01(읽기 전용 프로필·업적), RD-19 §9(완료 확인 전 진행 입력 차단)
- 실제 구현: `UI/RunMapView.cs:561~564`(일반 오류 문구), `:372,387`(상태 문구), `:161~191`(설정 3종). "저장 재시도"·"정산 재개" 문구·오버레이 0건
- 데이터 근거: 해당 없음(UI 계약)
- 관련 Issue: #246(POP-01·OVL), #245(PNL-01), #236·#247(설정 틀). 음량·속도 연결은 MS-10·11
- 근본 원인: R1(레거시 저장 경로라 공식 실패 상태가 화면에 오지 않음) + R3(UI가 Core 계약을 다 넘기지 않음)
- 영향: 저장 실패 시 사용자가 재시도·복구 경로를 알 수 없음. 정산 대기 런 재개 불가 가능
- 우선순위: P1 / 근거 수준: CONFIRMED-STATIC(코드에 없음) + DESIGN-GAP 아님(계약 있음)
- 기존 발견과의 관계: RA-F03·RA3-F001의 화면 쪽 증상. RA3-F010(결과·프로필 레거시)과 인접
- 수정 후보: RA3-W19
- 향후 검증: 저장 실패 주입 → 7가지 버튼 동작, 정산 대기 재시작 → OVL-02(W08·IMP-068)

**RA3-F040 — 보스 단계·처형 위험·페이즈, 유물 남은 한도, 노드 버프 잔여 기간, 피의 제단 HP 8 표시가 없음**
- 관련 기능: 전투 HUD·예고, 맵·노드, 이벤트
- 현상: 전투 화면에는 레거시 `IntentLabel`과 "처형 오라 n턴"만 있다. 보스 행동 단계, B4 처형 3·6·9단계 위험, B5 HP 25 이하 페이즈, 유물 남은 사용 한도, 노드 버프 잔여 기간, 피의 제단 ①(HP 8, HP 8 미만 비활성, HP 8이면 패배라는 표시)이 없다.
- 공식 계약: RD-16 §6~§9의 표시 위임, RD-17 사용 기록, RD-18 §7·§8·§13 → RD-20
- 실제 구현: `UI/BattleScreenView.cs:615~616, 705`. UI 전체에서 노드 버프·제단·유물 한도 표시 0건
- 관련 Issue: #238(보스 HUD·예고), #242(노드 버프), #244(제단), #243·#238(유물 한도)
- 근본 원인: R3 + R1(레거시 런 상태에는 노드 버프·유물 사용 기록이 없음, RA-F03)
- 영향: 보스전·제단 선택에서 정보 없이 결정. 제단 HP 8 선택이 즉시 패배가 될 수 있는데 경고가 없음
- 우선순위: P2 (제단 패배 경고 부분은 사용자 손해가 커서 #244 완료 조건에 필수로 넣을 것을 권장) / 근거: CONFIRMED-STATIC
- 기존 발견과의 관계: RA-F04(보스 정보 없음)·RA3-F029(진화 진행도 표시)와 같은 묶음
- 수정 후보: RA3-W20
- 향후 검증: 보스전 B4·B5 표시 확인, 제단 HP 7·8·9(역사 테스트 #19)

**RA3-F041 — 동시 구현 수 운영 원칙이 공식 계획(2개)과 현재 PM 운영(1개)에서 다름**
- 관련 기능: 계획·운영
- 현상: PM 지시서는 "현재 운영 원칙은 단일 작업 실행"이라고 한다. 공식 계획은 IP-00 51줄 "최대 동시 구현 2", IP-04 25줄 "최대 동시 제품 구현은 2개", `work-items.json` `max_parallel_implementation: 2`다.
- 불일치: 공식 문서·데이터를 바꾸지 않은 채 운영만 1개로 하고 있다. 재편 시 어느 값을 기준으로 할지 기록이 없다.
- 관련 Issue: 없음(운영 문서)
- 근본 원인: R6(정본·운영 기록 이중화)
- 영향: 순서 제안(EXEC-03 §29·§32의 병행 제안)이 공식 값(2)을 근거로 쓰였다. 운영 기준과 계획 기준이 다르면 Ready 판정(RDY-12 동시 작업 충돌 확인)이 흔들린다
- 우선순위: P3 / 근거: CONFIRMED-STATIC(문서) + PROPOSAL(정리 방향)
- 수정 후보: 기존 RA3-W18(계획 데이터 정합성)에 포함. 별도 후보를 만들지 않는다
- 향후 검증: 재편 PR에서 IP-00·IP-04·`work-items.json`과 PM 운영 기록 대조

### 44.2 기존 발견 보정 (ID 유지, 원문 보존, 보정 내용만 기록)

| 발견 | 보정 | 근거 |
|---|---|---|
| RA3-F019 | "F04 '최대 10'은 데이터상 미사용"은 **철회**. 일반·정예 전투의 동시·전체 적은 설계상 최대 4기이고, 10은 생성 예산 상한이다. 남는 내용은 "인카운터가 층별 위치에 고정되어 있어 MS-09 랜덤 맵에서 같은 전투가 반복될 수 있음"뿐이다. 위치 고정 자체도 단일 경로 MVP 계약(RD-18 §9)이다. P2 유지, 성격을 "MS-09 다양성 후보"로 좁힘 | RD-16 §5, RD-18 §9 |
| RA3-F007 | 공식 근거 추가: TB-17 키 조회 계약, RD-20 §13 `[MISSING:key]`. 문구 표가 공식 스키마(RD-18)에 없다는 점이 핵심 | §38.2, §42.2 |
| RA3-F017 | 성격 명확화: 레거시 기대값 검사(R1~R16)는 레거시 데이터끼리의 검사이고 공식 데이터는 R17로 검사된다. 문제는 "공식 설계 기대값 검사 없음 + 정본 지정 충돌". P1 유지 | §42.3 |
| RA3-F018 | 공식 근거 추가: TECH-01 TD-07, RD-11 §3 M01 | §38, §39.7 |
| RA3-F020 | 공식 기술 계약 위반으로 격상(TB-12). P1 유지 | §38.2 |
| RA3-F021 | 근거 추가: TB-09·DD-09 | §38.2 |
| RA3-F022 | 근거 추가: `rc-mapping.json` `approved_contracts: 0`(실제 2), `pending-ready-checks.json` `rc_contracts_pending: 54`(실제 52), 검사기가 요약 필드 미검사 | §41.2 |
| RA3-F024 | 근거 추가: RD-20 §7.1 단축키(S·F 삭제) 위반 `BattleScreenView.cs:167~168` | §39.5 |
| RA3-F026 | 근거 추가: TB-10(코드 TMP 0), V-01·V-02, TECH-01 R-06 | §38.2 |
| RA3-F027 | 공식 UI 계약(RD-20 UI6-2) 위반 확인 | §39.5 |
| RA-F04 | P1 유지(정적 근거). 근거 추가: Core 승리 조건 정상(`BattleContext.cs:2380~2403`), RD-21 G13 보스 대상 가능인데 UI 불가 | §42.1 |
| RA3-F006 | 근거 추가: RD-21 G13·G15 PreSelectedSequence 두 대상 | §39.6 |

철회·병합된 발견 ID: 없음. RA3-F019는 ID를 유지하고 문구 일부만 철회했다.

### 44.3 신규 작업 후보 (RA3-W19~W20)

| 후보 | 내용 | 처리 구분 | 대응 발견 | 권장 MS | 선행 |
|---|---|---|---|---|---|
| RA3-W19 | RD-20 저장·정산·오류 오버레이(POP-01 7가지, OVL-01~03), 설정 틀(POP-03 중 MS-07 몫: 16:9·색약 모드·설정 저장), 읽기 전용 프로필·업적 패널(PNL-01) | 기존 Issue 수정(#246·#245·#236/#247 완료 조건에 추가). 신규 Issue 아님 | F039 | MS-07(음량·속도 항목은 MS-10·11) | #246(+W01) |
| RA3-W20 | 표시 계약: 보스 단계·처형 위험·페이즈(#238), 노드 버프 잔여 기간(#242), 피의 제단 HP 8 경고(#244), 유물 남은 한도(#243·#238) | 기존 Issue 수정 | F040, RA-F04 | MS-07 | #246(+W01) — 레거시 런 상태에는 표시할 값이 없음 |

RA3-W18(계획 데이터 정합성)의 범위를 넓힌다(새 ID 없음): 요약 필드 3개 갱신 또는 검사기 대상 추가, 동시 구현 수 기준(F041) 정리, #243·#244·#236·#242 → #246 선행 추가 후보(§41.3).

신규 Issue 필요 후보 수는 EXEC-03과 같다(W01·W03·W08·W13). W01은 §43.3에 따라 #246 확장으로 처리되면 신규 Issue가 아니게 된다. 수량은 확정하지 않는다.

## 45. 기존 141개 작업 변경분 재평가 (PM-F07)

EXEC-03 §25.1 표(141행)는 그대로 둔다. 아래는 이번 근거로 **판정 또는 권장 처리·근거가 바뀐 작업만** 적었다.

결과 요약: **6판정이 바뀐 작업은 0개다.** 권장 처리 또는 근거가 바뀐 작업은 19개다. 집계(완료 KEEP 87·MODIFY 6, 미완료 KEEP 2·MODIFY 43·REPLACE 3)는 그대로다. 분석상 HOLD 판정은 0개이고, GitHub HOLD 표시(#384 기록)가 있는 작업 7행(#234·#240·#243·#244·#246·#258·#260 계열, 표의 "HOLD(#384)" 표기)은 상태를 바꾸지 않았다.

| Issue | IMP | 완료 상태 | 기존 판정 | 변경 후 판정 | 변경 근거 | 공식 문서 | 코드·데이터 | 발견 | 후보 | MS 영향 | 의존성 영향 | 완료 이력 보존 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| #237 | IMP-052A | 미완료 | MODIFY | MODIFY | 권장 처리의 "최대 10 표시 용량" 철회 → 적 4·아군 4 + 보스 독립 영역 + 플레이어 본체 | RD-16 §5, RD-18 §9, RD-20 §5.1 | EncounterDef 최대 4 | F019 보정, RA-F04, F013 | W07 | MS-07 유지 | IMP-087 선행 후보 유지 | 해당 없음 |
| #238 | IMP-052B | 미완료 | MODIFY | MODIFY | 보스 단계·처형 3·6·9·페이즈·유물 한도 표시 추가 | RD-16 §6~§9, RD-17, RD-20 | `BattleScreenView.cs:615~616` | F040 | W20 | MS-07 | #246(+W01) 이후 권장 | 해당 없음 |
| #239 | IMP-053 | 미완료 | MODIFY | MODIFY | 개별 공격(1공격 = 1 JU)·남은 공격이 있어도 턴 종료가 **공식 계약**. W02 범위가 UD-01 결정에 막히지 않음(전체 자동 공격 버튼만 미결). G13·G15 두 대상 입력 필요 | RD-20 §7.1, RD05-R05, RD-21 PACKAGE | `TurnFlow.cs:66~81` | F004, F006 | W02 | MS-07 | 변화 없음 | 해당 없음 |
| #235 | IMP-050C | 미완료 | MODIFY | MODIFY | TMP 방향·키 조회 문구가 공식 기술 계약 | TB-10, TB-17, RD-20 §13 | TMP 0건, `GameDataLoader.cs:297` | F007, F026 | W04 | MS-07 | 변화 없음 | 해당 없음 |
| #236 | IMP-051 | 미완료 | MODIFY | MODIFY | 새 런 비활성(UI6-2)·레거시 저장 안내(§4.1)가 공식 UI 계약 | RD-20 UI6-2·§4.1·§11.3, RD-19 §3·§10 | `RunMapView.cs:405~410, 490~492` | F027 | W19 | MS-07 | #246(+W01) 선행 추가 후보 | 해당 없음 |
| #242 | IMP-055 | 미완료 | MODIFY | MODIFY | 노드 버프 잔여 기간 표시, 노드 고유 ID 준비의 공식 근거(TD-07, RD-11 §3) | RD-11 §3·§4, RD-18 §7·§13, TECH-01 TD-07 | — | F018, F040 | W20 | MS-07(분기 MS-09) | #246(+W01) 선행 추가 후보 | 해당 없음 |
| #243 | IMP-056A | 미완료 | REPLACE | REPLACE | H05로 공식 보상·상점 연결 책임이 이미 #243에 있음. W01과 중복 없음. 선행에 #246 추가 후보 | IP-08 H05, RD-17 N08 | `RunMapView.cs:910` | RA-F02, F040 | W20 | MS-07 | **#246 선행 추가 후보** | 해당 없음 |
| #244 | IMP-056B | 미완료 | REPLACE | REPLACE | H05에 이벤트·휴식 공식 연결 없음 → 공식 연결 조항 추가 권장 유지. 제단 HP 8 경고 | RD-12 §7, RD-18 §8, RD-11 §5 | `RunMapView.cs:895` | RA-F01, F040 | W20 | MS-07 | **#246 선행 추가 후보** | 해당 없음 |
| #245 | IMP-057A | 미완료 | MODIFY | MODIFY | PNL-01 읽기 전용 프로필·업적 패널 | RD-20 PNL-01 | — | F010, F039 | W19 | MS-07 | 변화 없음 | 해당 없음 |
| #246 | IMP-057B | 미완료 | REPLACE | REPLACE | H05 범위와 W01이 크게 겹침 → #246 확장 권장으로 정정(§43.3). POP-01·OVL 추가. UD-07은 공식 계약 | IP-08 H05, RD-19 §3·§9·§10, RD-20 §4.1·§11 | `RunMapView.cs:561~564, 623` | RA-F03, F001, F002, F039 | W01(통합), W19 | MS-07 런 흐름 첫 작업(#234·#235 다음) | 다른 런 흐름 화면의 선행 후보 | 해당 없음 |
| #234 | IMP-050B | 미완료 | MODIFY | MODIFY | 입력 잠금 Core 소유(TD-05), 한 세션 진입점(RD-02), 14×6 매트릭스 | TECH-01B TD-05, RD-02 §1·§5, RD-20 §12 | — | F001 | — | MS-07 첫 작업 | 변화 없음 | HOLD 유지 |
| #247 | IMP-059A | 미완료 | MODIFY | MODIFY | RC-UI01/02 MS-07 통합 검증 책임 확인. 병행 제안 삭제(순차) | IP-08 2026-12-19 | `rc-mapping.json` | F015 | — | MS-07 마지막 | 변화 없음 | 해당 없음 |
| #249 | IMP-080 | 미완료 | MODIFY | MODIFY | 속도 1x/1.5x/2x·스킵은 표시 전용 → MS-10. MS-10·MS-11 병행 제안 삭제 | RD-20 | — | F016, F031 | W09 | MS-07 기능 로그 / MS-10 / MS-11 / MS-12 순차 | 변화 없음 | 해당 없음 |
| #250 | IMP-060 | 미완료 | MODIFY | MODIFY | 시뮬레이터 레거시 전용은 TB-12 공식 계약 위반. RD-21 §20.2 Core 직접 실행 | TB-12, RD-21 §20.2 | `RunSimulator.cs:39` | F020 | W06 | MS-08 | 변화 없음 | 해당 없음 |
| #251 | IMP-061A | 미완료 | MODIFY | MODIFY | "소환·마법·혼합 전략 정책으로 재정의"를 정정: RD-21의 BOT-TEMPO 정의는 유지하고, 전략 축(소환·마법·함정·혼합)은 RD-21 개정(REVISION-DESIGN-01)으로 추가 | RD-21 §20.2, DEC-01~07 | — | F011, F012 | W11 | MS-08 | 변화 없음 | 해당 없음 |
| #260 | IMP-067 | 미완료 | MODIFY | MODIFY | RC-UI01/02 최종 Unity 통합 검증 책임, TB-09·DD-09 | IP-08 2026-12-19, TECH-01B | PlayMode 8개 레거시 | F021 | W08 | MS-12(최종분) | 변화 없음 | HOLD 유지 |
| #203 | IMP-041C | 완료 | KEEP | KEEP | F019 보정(최대 4는 설계값). MS-09 풀 방식은 후보로 유지 | RD-16 §5, RD-18 §9 | EncounterDef 25 | F019 | W13 | MS-09 후보 | 변화 없음 | 완료 이력 보존, 재개 없음 |
| #176 | IMP-029A | 완료 | KEEP | KEEP | 노드 고유 ID 공식 근거(TD-07, RD-11 §3) 추가 | TECH-01 TD-07, RD-11 §3 | `RunMapLayout` | F018 | W12 | MS-09 후보 | 변화 없음 | 완료 이력 보존 |
| #208 | IMP-045A | 완료 | KEEP | KEEP | v5는 확정하지 않음(§43.4) | RD-19 §4·§10, TD-08 | `OfficialRunSave.cs` | F018 | W12 | MS-09 후보 | 변화 없음 | 완료 이력 보존 |

기존 MS-07 아트·사운드 작업(IMP-058A*·058B 17건+), #131, #383·QA 결함의 이동·분할 후보는 EXEC-03 §25·§27·§29 그대로 보존한다. 새 근거가 없어 바꾸지 않았다.

## 46. 사용자 결정 최종표 (PM-F08)

상태 구분: ALREADY APPROVED / OFFICIAL CONTRACT EXISTS / PM PROPOSAL / USER DECISION REQUIRED / SUPERSEDED / UNVERIFIED. 이미 승인됐거나 공식 계약에 있는 내용은 다시 묻지 않는다.

| UD | 결정 대상 | 기존 승인 근거 | 공식 계약 근거 | 상태 | 남은 결정 범위 | 선택 가능한 대안 | PM 검토용 권장안 | 영향 작업 | 필요 시점 |
|---|---|---|---|---|---|---|---|---|---|
| UD-01 | 전투 공격 조작 | 사용자 확정 REV-13(원문 미확인, v0.5 접근 불가) | RD-20 §7.1(개별 즉시 공격, 1공격 = 1 JU, 공격 사이 카드 사용 자유), RD05-R05(남은 공격 있어도 턴 종료 허용), RP-06 F17 | **OFFICIAL CONTRACT EXISTS** (개별 공격·공격 없는 턴 종료) + 잔여 **USER DECISION REQUIRED** | 전체 자동 공격 버튼 도입 여부, 있다면 대상 자동 선택 규칙·공격 순서·중복 방지 | (a) 버튼 없음 (b) 턴 종료와 분리된 전체 자동 공격 버튼 | (b) 참고. 대상 규칙은 RD-05 도발·등장 순서를 재사용 | #239, RA3-W02, IMP-061 정책 | MS-07 전투 입력 착수 전 |
| UD-02 | 함정 시스템 | 사용자 확정: 소환·마법·함정·혼합 전략 검토 | 없음(공식 RP/RD·데이터·코드에 함정 없음) | **USER DECISION REQUIRED** | 독립 Trap 유형 여부, 설치 슬롯·한도(3개는 기존 제안일 뿐 확정 아님)·비용·발동·동시 발동 순서·전투 종료 처리·보스 대응 | (A) 스킬 + 지연 발동 키워드 (B) 독립 Trap 유형 (C) 몬스터 특성형 | (A) 참고(데이터·저장 변경 최소, `TriggerBus` 재사용) | RA3-W10, CardDef·저장·UI, MS-08 전략 검증 | MS-07 중반 전 |
| UD-03 | 클래스별 덱 전략 세부 구성 | 사용자 확정 자유 덱빌딩 C안·클래스 차별화 C안 | RD-15 182카드·100몬스터 확정 | **PM PROPOSAL** | 전략별 최소 카드 수·추가 카드 필요 여부(밸런스 수치 아님) | MS-07 현 구성 유지 / MS-07에 카드 추가 | 현 구성 유지 후 MS-08 측정 결과로 결정 | MS-08 | MS-08 초 |
| UD-04 | 마법 덱의 보스 대응 | 사용자 확정 마법 전략 검토 | RD-04 §11(광역은 보스 본체 제외), RD-21 G13(단일 대상, 보스 본체 포함) | **USER DECISION REQUIRED**(범위 축소) | 단일 대상 피해 카드가 보스 대응에 충분한지에 따른 보강 여부. G13처럼 보스를 칠 수 있는 카드가 이미 있다는 점은 확정 | 카드 보강 / 보스 대상 규칙 추가 / 현행 유지(혼합 유도) | MS-08 측정 전에는 현행 유지, MS-08 결과로 결정 | RA3-W11, #251 | MS-08 측정 후 |
| UD-05 | 랜덤 분기 맵 설계 변수 | 사용자 확정 MS-09 랜덤 분기 맵. RP-06 F84 개정(가변 맵은 후속 범위) | RD-11 §2·§3(9노드·중간 휴식 무작위·그래프 ID 계약), RD-21 §1.2(Post-MVP) | **USER DECISION REQUIRED** | 방문 노드 수, 분기·합류, 경로 길이, 노드 유형 분포, 저장 구조(v5 여부는 이 결정 뒤) | 설계 후 결정 | MS-07에서는 노드 ID 위치 독립만 준비 | MS-09 전체, RA3-W12·W13 | MS-08 종료 전 |
| UD-06 | 튜토리얼·도감·통계·편의 기능 범위 | — | RD-20 PNL-01(읽기 전용 프로필·업적), RD-13 통계 | **OFFICIAL CONTRACT EXISTS**(프로필·업적 패널) + 잔여 **USER DECISION REQUIRED** | 도감 포함 여부, 튜토리얼 범위 | 튜토리얼만 / 튜토리얼 + 통계 / 전부 | 공식 계약(PNL-01)만 MS-07, 도감은 결정 대상 | #245, #246(+W01 튜토리얼 플래그) | MS-07 초 |
| UD-07 | 레거시 저장 파일 처리 | RD-19 §10 승인(A-04) | RD-19 §10(보존·비변환), RD-20 §4.1·§11.3(타이틀 안내) | **OFFICIAL CONTRACT EXISTS** → 사용자 결정 목록에서 제외(SUPERSEDED) | 없음. 안내 문구의 실제 표현은 구현 단계 | — | 공식 계약대로 구현 | #236, #246 | — |
| UD-08 | 정본 체계·CI design 잡 재지정 | 저장소 `CLAUDE.md`(사용자 지시로 작성) | PM-01 P42·IP-00(RP/RD 정본) ↔ `CLAUDE.md`·스킬(`01` §7 정본) | **USER DECISION REQUIRED** | `docs/design`을 레거시 기록으로 표시할지, CI 기대값을 공식 설계로 바꿀지 | 레거시 표시 + CI 재지정 / 공존 유지 | 레거시 표시 + 공식 설계 기대값 검사 추가 | RA3-W05, 모든 데이터 PR | REVISION-DESIGN-01 |
| UD-09 | RA3-W01 형태 | — | IP-08 H05(#243·#246 공식 연결 배정) | **PM PROPOSAL**(권장 정정) | 신규 Issue 분리 또는 #246 확장 | (a) 신규 선행 Issue(H05 일부 이관 필요) (b) #246 확장 | **(b) #246 확장**으로 정정(§43.3). EXEC-03 권장 (a)는 원문 보존 | #246, #243·#244 선행 | MS-07 착수 전 |
| UD-10 | 출시 식별 정보 확정 시점 | — | 없음 | **USER DECISION REQUIRED** | companyName·제품명 확정 시점(저장 경로가 묶임) | 저장 경계 전환과 함께 / 출시 직전 | 저장 경계 전환(#246)과 같은 시점 | #246, #263 | MS-07 |

추가 결정 후보는 만들지 않았다. RA3-F041(동시 구현 수)은 PM 운영 문서 정리 사항이며 사용자 결정 항목으로 올리지 않는다.

이미 승인된 주요 방향(지시서 15.1)은 다시 묻지 않는다: 자유 덱빌딩 C안, 소환 중심 덱 강제 금지, 소환·마법·함정·혼합 전략 검토, 클래스 차별화 C안, 가로형 전장 A안, 플레이어·보스 독립 표현, 애니메이션 D안, 카드 강화 제거, MS-07 이미지·사운드 제외, MS-08 기능 테스트·밸런스, MS-09 랜덤 분기 맵, MS-10 이미지·애니메이션, MS-11 사운드·BGM, MS-12 최종 통합 QA.

## 47. 마일스톤 순차 구성과 단일 작업 원칙 (PM-F09)

### 47.1 순서 정정

**확정 순서: MS-07 → MS-08 → MS-09 → MS-10 → MS-11 → MS-12. 마일스톤 사이 병행은 권장하지 않는다.**

EXEC-03에서 아래 병행 제안은 **실행 권장에서 삭제**하고, 기술적으로 병행이 가능하다는 의존성 자료로만 남긴다. 원문(§15.5, §15.6, §29, §30.1, §32)은 지우지 않았다.

| 위치 | EXEC-03 원문 | EXEC-04 처리 |
|---|---|---|
| §15.5 2번 | 화면별 연결 넷은 "병렬 가능(최대 동시 2 규칙 준수)" | 순차 실행. 병렬 가능성은 의존성 자료로만 |
| §15.5 3번, §15.6 10번 | 전투 화면은 1번과 "독립적이라 병렬 가능" | 같음. 실행은 순차 |
| §30.1 | TECHNICAL-RECOMMENDATION "전투 화면 작업 병행" | 실행 권장에서 삭제 |
| §32 1·2·4번 | W01 ∥ 전투 화면, 4번 "2·3과 일부 병행" | 순차(§47.2) |
| §32 8번 | MS-10 "MS-09와 일부 병행 가능" | 삭제. MS-09 완료 후 MS-10 |
| §32 9번 | MS-11 "MS-10과 병행" | 삭제. MS-10 완료 후 MS-11 |
| §29 MS-10 행 | 맵 이미지 MS-09 후 | 유지(순차와 일치) |

### 47.2 마일스톤별 책임과 MS-07 내부 순서 (단일 작업 기준)

| MS | 책임 | 포함 | 제외 |
|---|---|---|---|
| MS-01~06 | 완료 이력 보존 | 완료 92(MS-01~06) — 재개 없음 | — |
| MS-07 | 제품 기능 + 이미지 적용 전 UI | 공식 런 통합, 불필요 기능 제거 후보, 플레이어·보스 표현 구조, 전투 기능, 클래스 고유 기능, 화면·입력, 맵(단일 경로), 보상·상점·이벤트·휴식, 저장·복원, 결과·프로필·해금, 기본 컴파일·필수 CI | 최종 이미지 제작, 최종 애니메이션, 이미지 제작 사양 확정, 사운드·BGM 제작, 임시 사운드 적용, 집중 기능 QA·밸런스, 랜덤 분기 맵, 외부 PC 최종 QA |
| MS-08 | 집중 기능 테스트·중간 밸런스·결함 수정·재검증 | 단일 경로 런 검증, 클래스별 전략 검증, 시뮬레이터(W06·IMP-060~064·081), #248 기능 검증분 | 이미지·사운드 |
| MS-09 | 랜덤 분기 맵 구현·기능 테스트·수정·재검증 | 맵 생성, 분기·합류, 경로 선택, 노드 배치, 보스 도달 가능성, 저장·복원, 이동·보상 중복 방지(W12·W13) | 별도 밸런스 재평가 마일스톤으로 확대하지 않음 |
| MS-10 | 이미지·애니메이션 | 이미지 규격 → 리소스 → 개별·공용 애니메이션(D안) → 시각 효과 → 속도·스킵 → 시각 QA | 사운드 |
| MS-11 | 사운드·BGM | 음향 규격·라이선스 → 재생 구조 → 행동·UI 음향·BGM → 음량·설정 저장 → 동기화 QA | — |
| MS-12 | 최종 통합 QA·출시 준비 | W03 2단계 마무리, 전체 회귀·자동화·Unity 통합(IMP-065~070 최종분), 외부 PC·장시간·메모리, 출시 빌드·배포 무결성 | — |

MS-07 내부 권장 순서(한 번에 한 작업, 의존성 기준). 선행 설계(REVISION-DESIGN-01: UD-01·02·06·08·10 결정, RA3-W07 기능 배치 계약·RD-20 배치 개정, RA3-W04 문구 표 설계, RC 확정)는 MS-07 착수 전 별도 승인 대상이다.

| 순서 | 작업 | 이유 |
|---|---|---|
| 1 | #234 입력 잠금·소유권(명령 경계 정의 포함) | 공식 선행상 #236·#242·#246·#239의 선행 |
| 2 | #235 글꼴·문자열(TMP, 문구 표 소비) | #236·#242·#246의 공식 선행 |
| 3 | #246 확장(W01 포함): 세션 조정자·저장 경계 v4/v3 일괄 전환·판정 술어 단일화·정산 조정 + W19 저장 오버레이 | RA-F01~03(P0)의 공통 원인 해결. 저장 경계는 한 번에 |
| 4 | #236 타이틀·클래스 선택 | 세션 생성·이어하기 화면 |
| 5 | #242 맵·노드 | 세션 노드 상태 |
| 6 | #243 보상·상점 | H05 |
| 7 | #244 이벤트·휴식(공식 연결 조항 추가) | RA-F01 |
| 8 | #245 결과·프로필·해금(PNL-01) | 정산 결과 표시 |
| 9 | #237 전장 배치(보스·플레이어 본체) | W07 계약 필요 |
| 10 | #238 HUD·예고(W20) | #237 다음 |
| 11 | #239 카드·대상·개별 공격(W02) | #238 다음 |
| 12 | #240 NEC·HOL 특수 선택, #241 ELE·BEA 특수 선택 | #239 다음 |
| 13 | W09 기능 로그, W10 함정(UD-02 후), W15 덱 조회 | 기능 보완 |
| 14 | W08 공식 경로 PlayMode 스모크 → W03 1단계(레거시 제품 경로 차단) | 통합 전 검증 |
| 15 | #247 기능 통합(아트·음향 선행 제거 후) | RC-UI01/02 MS-07 통합 검증 |

전투 화면(9~12)을 런 흐름(3~8)보다 먼저 해도 의존성상 문제는 없다. 순서를 위처럼 둔 이유는 P0 세 건이 런 흐름에 있어서다.

### 47.3 수정안 적용 시 영향 (계획 데이터)

- 공식 `milestones.json`은 MS-01~09만 있다. 새 구조를 반영하려면 MS-09(통합 QA·빌드 6건: IMP-065~070)를 MS-12로 옮기고, MS-09(랜덤 맵)·MS-10·MS-11을 새로 만들며, MS-07의 IMP-058*(이미지)·음향 관련 작업을 MS-10·MS-11로 옮겨야 한다. 이름이 같은 MS-09의 의미가 바뀌므로 이동 순서를 먼저 정해야 한다(EXEC-03 §33 동일).
- IMP-059A의 선행 25개 중 IMP-058* 17개와 IMP-080을 떼어 내야 MS-07 기능 통합이 MS-10 아트를 기다리지 않는다.
- 동시 구현 수(F041)는 재편 때 하나로 정리한다.
- 실제 Milestone 변경·Issue 이동·수량 확정은 하지 않았다(후속 상세 설계와 사용자 승인 대상).

## 48. v0.5 기획서 대조 (UNVERIFIED)

- v0.5 기획서(REVISION-PLAN-01)는 이번 환경에서도 찾지 못했다(컨테이너 전체 파일 검색, EXEC-03 §4와 같음).
- 따라서 REV-01~38과 MS07-R01~14의 원문 대조는 **UNVERIFIED**다. EXEC-03 §27의 MS07-R01~R14 재평가는 지시서에 인용된 요약을 근거로 한 것이고, 원문 대조가 아니다.
- REV-09~11 원래 정의는 임의로 복원하지 않았다.
- 판정 영향: v0.5 대조는 "기획서 전문 확보 시" 조건부 항목이라 필수 영역 미완료로 세지는 않는다. 다만 UD-01(REV-13)·UD-02(REV-15)·UD-03(REV-12·14·16)·UD-04(REV-14·20)의 "기존 승인 근거" 열은 원문을 보지 못한 상태에서 작성됐다는 한계가 있다.

## 49. 필수 구성 27개 항목 대응표 (지시서 §18.2)

| # | 항목 | 위치 |
|---|---|---|
| 1 | 기준선 및 분석 환경 | §2, §37.1~37.2 |
| 2 | 기존 분석 재사용 범위 | §3, §37.4 |
| 3 | 기존 EXEC-03 무결성 | §37.3, 채팅 최종 보고 |
| 4 | 전체 문서 인벤토리 | §5, §34, §41.1, §50 |
| 5 | 최종 분석 커버리지 | §50 |
| 6 | RP·RD·TECH·PM·IP 분석 | §5, §38, §39, §40 |
| 7 | Core 및 Unity 분석 | §7, §8, §42.1 |
| 8 | 공식 데이터 및 레거시 데이터 | §10, §39.1, §39.4, §42.2 |
| 9 | 공식 런 상태기계 통합 영향 | §15, §43 |
| 10 | 기존 및 신규 발견 전체 | §22(RA-F01~04, RA3-F001~F038), §44(RA3-F039~F041, 보정) |
| 11 | 근본 원인 분류 | §23, §44.1 각 발견의 원인 |
| 12 | 141개 전체 재평가표 | §25.1(원문 141행) |
| 13 | 기존 판정 변경분 | §45 |
| 14 | 추가 작업 후보 전체 | §28(RA3-W01~W18), §44.3(RA3-W19~W20, W18 확대) |
| 15 | 중복 및 책임 관계 | §41.4(duplicate-responsibility), §43.3 |
| 16 | 의존성 분석 | §26, §41.3 |
| 17 | 마일스톤 재편 후보 | §29, §47 |
| 18 | 사용자 결정 후보 | §30, §46 |
| 19 | 기존 승인 사항 | §30.1, §46 끝, §40.2(IP-08) |
| 20 | 미확정 사항 | §35, §46, §48, §50.2 |
| 21 | 테스트 및 CI 분석 | §20, §42.3 |
| 22 | 향후 실제 검증 필요 범위 | §35, §43.5, §50.2 |
| 23 | PM-F01~10 처리 결과 | §52 |
| 24 | V01~V64 최종 검증표 | 원 V표(EXEC-03) + §51(EXEC-04 최종) |
| 25 | 기존 HOLD 및 미완료 QA | §21, §33, §50.3 |
| 26 | 변경 이력 | §36.3, §53.2 |
| 27 | 최종 판정 | §36.1(EXEC-03), §53.1(EXEC-04) |

## 50. 최종 분석 커버리지와 미확인 사항

### 50.1 커버리지 (EXEC-04 반영)

"완료" = 본문을 읽고 근거로 씀. "부분" = 목차·일부 절만. 단순 열람은 완료로 세지 않았다.

| 영역 | 전체 | 완료 | 부분 | 미분석 | 근거 |
|---|---|---|---|---|---|
| RP | RP-00~06 (7) | 7 (RP-00은 색인 서술부, RP-06 F 목록 114 + 서술부) | 0 | 0 | §6, §40.1 |
| RD | RD-00~22 (23) + RD-18 부록 | 10: RD-02, RD-11, RD-15, RD-16, RD-17, RD-18(+부록), RD-19, RD-20, RD-21, RD-22 | 13: RD-00, 01, 03, 04, 05, 06, 07, 08, 09, 10, 12, 13, 14 (목차 전체 + 일부 절 + 지시서 8.1~8.4 주제 대조) | 0 | §5, §39 |
| TECH | 2 | 2 | 0 | 0 | §38 |
| PM | PM-00~08 (9) | 9 | 0 | 0 | §5 |
| IP | IP-00~08 (9) | 9 | 0 | 0 | §5, §40.2 |
| 요구사항 추적 | 114 | 114 | — | — | §6, §40.3 |
| Core | 전체 | 호출 경로 단위 + EXEC-04 필요 경로 | 상태이상·키워드 내부 세부(지시서 PM-F05 범위 밖) | — | §7, §42.1 |
| Unity | UI·씬·프리팹 | 전체 경로 | 보조 스크립트 | — | §8 |
| 공식 데이터 | 16표 644행 | 행 수·참조 무결성(EXEC-03) + RD-15·RD-18 의미 대조(EXEC-04) | 밸런스(MS-08 몫) | — | §10, §39 |
| 레거시 데이터 | DesignData 32 | 레거시로 확인 | — | — | §10 |
| 테스트·CI | — | PlayMode 8, 세션 EditMode 5, CI 잡 2개, `check_design.py` R1~R17 구조 | dotnet 테스트 개별 본문 | 실행(금지) | §20, §42.3 |
| 구현 계획 데이터 | 11 | 11 | — | — | §26, §41 |
| 기존 제품 Issue | 141 + #131 | 141 개별 + 변경분 19 | 댓글 전문(선택) | — | §25, §45 |
| QA·HOLD | G01~07, EXT-01~27, AUDIT-05, M10 | PR 기록 | — | 계약 원문(저장소·Issue에 없음) | §21 |
| v0.5 기획서 | 1 | 0 | 0 | — (접근 불가, UNVERIFIED) | §48 |

### 50.2 미확인 사항 및 실제 검증 필요 (EXEC-03 §35에 추가)

| 항목 | 상태 | 필요한 검증 |
|---|---|---|
| RD-00·01·03~10·12~14 서술 전문 | 부분 분석 | 다음 실행 또는 REVISION-DESIGN-01에서 전문 대조. 해당 규칙의 Core 구현은 MS-01~06 완료 Issue로 존재 |
| RA3-F039 저장 실패·정산 재개 화면 | CONFIRMED-STATIC(부재) | 실패 주입 PlayMode(W08), IMP-068 |
| RA3-F040 표시 계약 | CONFIRMED-STATIC(부재) | 보스 B4·B5, 제단 HP 7·8·9(역사 사례 #19) |
| RA-F04 보스전 진행 | UNVERIFIED(Player 재현 없음) | 실제 보스전, 특히 하수인 계속 소환 패턴 |
| IP-08 진척 92 ↔ GitHub 93 | 기록 시점 차이로 판단 | 다음 계획 갱신 PR에서 반영 여부 확인 |
| v0.5 기획서 | UNVERIFIED | 사용자 제공 시 REV-01~38·MS07-R01~14 대조 |
| dotnet·Unity 테스트 결과 | 실행 금지로 미확인 | CI 결과 열람 또는 후속 실행 |

### 50.3 기존 HOLD·QA 상태 (변경 없음)

MS-07 HOLD(#384·#386 기록), #131, AUDIT-05, #383 Open(검토 중), M10 FAIL, G02~G04 실패·차단·미실행, EXT-01~27 NOT RUN을 그대로 보존했다. 이번 실행은 어떤 HOLD도 해제하거나 바꾸지 않았다.

## 51. V01~V64 최종 재판정 (EXEC-04)

EXEC-03 원 표(위 "V01~V64 검증 결과")의 ID와 정의는 그대로다. 아래는 EXEC-04 최종 판정이다. 기존 PASS는 새 근거로 바뀐 경우에만 다시 평가했다.

### 51.1 집중 확인 7개

| ID | 항목 | 기존 판정 | 추가 분석 범위 | 확보 근거 | 최종 판정 | 남은 제한 |
|---|---|---|---|---|---|---|
| V11 | RP 전체 분석 | PARTIAL | RP-00~05 서술부, RP-06 서술부 | §40.1 (F84 개정, RP-00 §1 D 번호 이관 계획) | **PASS** | 없음(표 본문은 EXEC-03 114행으로 처리) |
| V12 | RD-00~22 전체 분석 | PARTIAL | RD-15·16·17·18(+부록)·20 나머지·21 전문, RD-02·11 전문, 표 스크립트 대조 | §39 | **PARTIAL** | RD-00·01·03~10·12~14 서술 전문 미독(13개). 지시서 8.1~8.4 주제는 대조함 |
| V13 | TECH 전체 분석 | FAIL | TECH-01·TECH-01B 전문 | §38 | **PASS** | 없음 |
| V15 | IP-00~08 | PARTIAL | IP-03 서술부, IP-08 전문 | §40.2 | **PASS** | IP-08 과거 승인 메시지 전문 일부는 문서 스스로 "미확보"라 적음 |
| V17 | Core 전체 | PARTIAL | 보스 승리·대상, 사건 목록 소비, TMP, 턴 상한, 표시·단축키·설정·저장 오류 경로 | §42.1 | **PASS** (PM-F05 범위 기준) | 상태이상·키워드 내부 구현의 줄 단위 전수는 하지 않음(지시서가 재전수 금지) |
| V33 | 상태 권한 | PARTIAL | TECH-01B·RD-02·RD-19·IP-08 H05 대조, 15개 권한표 | §43.1, §43.3 | **PASS** | 실행 검증 없음(§43.5) |
| V47 | 구현 계획·의존성 | PARTIAL | 미분석 4개 파일 + milestones·baseline-manifest 전수, 그래프 재검사 | §41 | **PASS** | 없음 |

### 51.2 전체 최종표

| ID | 항목 | EXEC-03 | EXEC-04 최종 | 비고 |
|---|---|---|---|---|
| V01 | 사용자 승인 확인 | PASS | PASS | EXEC-04 지시서(A안 승인) 확인 |
| V02 | Cloud 환경 확인 | PASS | PASS | 변경 없음 |
| V03 | develop·Tree·main 기준선 | PASS | PASS | §37.2 재확인 |
| V04 | EXEC-01·02 이력 구분 | PASS | PASS | §53.2에 EXEC-04 추가 |
| V05 | 기존 보고서 부재를 차단 조건으로 쓰지 않음 | PASS | PASS | EXEC-03 원본 확보·무결성 일치(§37.3) |
| V06 | RA-F01~04 추적성 보존 | PASS | PASS | — |
| V07 | 유실 ID 임의 복원 없음 | PASS | PASS | 신규 RA3-F039~, RA3-W19~ |
| V08 | 기존 PM 분석 근거 재사용 | PASS | PASS | — |
| V09 | 최신 확정 기획 보존 | PASS | PASS | §46 끝 |
| V10 | v0.5 접근 여부 명시 | PASS | PASS | §48 |
| V11 | RP 전체 분석 | PARTIAL | **PASS** | §51.1 |
| V12 | RD-00~22 전체 분석 | PARTIAL | **PARTIAL** | §51.1 |
| V13 | TECH 전체 분석 | FAIL | **PASS** | §51.1 |
| V14 | PM-00~08 | PASS | PASS | — |
| V15 | IP-00~08 | PARTIAL | **PASS** | §51.1 |
| V16 | 요구사항 추적성 | PASS | PASS | §40.3 분류 추가 |
| V17 | Core 전체 | PARTIAL | **PASS** | §51.1 |
| V18 | Unity 전체 | PASS | PASS | — |
| V19 | 씬·프리팹 | PASS | PASS | — |
| V20 | 화면 인벤토리 | PASS | PASS | RD-20 오버레이 부재 추가(F039) |
| V21 | 16표 분석 | PASS | PASS | 의미 대조 추가(§39) |
| V22 | 행 수 대조 | PASS | PASS | — |
| V23 | 전투·보스 | PASS | PASS | RA-F04 근거 보강 |
| V24 | 자유 덱빌딩 | PASS | PASS | — |
| V25 | 마법 전략 | PASS | PASS | UD-04 범위 축소 |
| V26 | 함정 전략 | PASS | PASS | — |
| V27 | NEC | PASS | PASS | RD-15 대조 일치 |
| V28 | ELE | PASS | PASS | RD-15 대조 일치 |
| V29 | BEA | PASS | PASS | RD-15 대조 일치 |
| V30 | HOL | PASS | PASS | RD-15 대조 일치 |
| V31 | 런 호출 경로 25단계 | PASS | PASS | — |
| V32 | 상태기계 지원 범위 | PASS | PASS | — |
| V33 | 상태 권한 | PARTIAL | **PASS** | §51.1 |
| V34 | 통합 대안 비교 | PASS | PASS | 10개 기준으로 보완(§43.2) |
| V35 | 영향 매트릭스 | PASS | PASS | — |
| V36 | 선행 의존성 | PASS | PASS | #246 선행 누락 후보 추가(§41.3) |
| V37 | RA-F01~04 재평가 | PASS | PASS | — |
| V38 | 저장·복원·정산 | PASS | PASS | §43.4 |
| V39 | 경제·메타 | PASS | PASS | — |
| V40 | UX·편의 | PASS | PASS | F039·F040 추가 |
| V41 | 레거시 제거·재사용 | PASS | PASS | TB-14 SO 보존 조건 추가 |
| V42 | 테스트·CI | PASS | PASS | §42.3에서 EXEC-03 서술 일부 정정(R17 게이트) |
| V43 | QA·HOLD 원문 확인 시도 | PASS | PASS | — |
| V44 | 완료 93 개별 | PASS | PASS | 표 보존 |
| V45 | 미완료 48 개별 | PASS | PASS | 표 보존 |
| V46 | 141 결과표 | PASS | PASS | 표 보존, 변경분 §45 |
| V47 | 구현 계획·의존성 | PARTIAL | **PASS** | §51.1 |
| V48 | #131·#247·#249 | PASS | PASS | — |
| V49 | MS07-R01~14 | PASS | PASS | v0.5 원문 대조는 UNVERIFIED(§48) |
| V50 | 독립 작업 발굴 | PASS | PASS | W19·W20 |
| V51 | 기존 Issue와 중복 확인 | PASS | PASS | W01·H05 중복 정리(§43.3) |
| V52 | 사용자 결정 정리 | PASS | PASS | §46 상태표 |
| V53 | MS-01~12 구조 유지 | PASS | PASS | EXEC-03의 MS 병행 제안을 순차로 정정(§47.1). 정정 전 원문은 순차 원칙과 맞지 않았음을 기록 |
| V54 | GitHub 재편 준비 | PASS | PASS | — |
| V55 | QA 실패·HOLD 보존 | PASS | PASS | §50.3 |
| V56 | 제품 코드·문서·데이터 변경 없음 | PASS | PASS | `git status` 깨끗 |
| V57 | GitHub 변경 없음 | PASS | PASS | GitHub 조회도 하지 않음 |
| V58 | Git 참조·작업 상태 변경 없음 | PASS | PASS | `git ls-remote`만 |
| V59 | 테스트·Unity·빌드·Player 실행 없음 | PASS | PASS | — |
| V60 | 최종 보고서 1개 | PASS | PASS | 같은 파일 갱신 |
| V61 | 커버리지·미확인 명시 | PASS | PASS | §50 |
| V62 | 전문·무결성 재확인 | PASS | PASS | 제출 전 재검사(채팅 보고) |
| V63 | 실제 MD 제출 | PASS | PASS | 첨부 제출(채팅 보고) |
| V64 | 후속 자동 착수 없음 | PASS | PASS | — |

EXEC-04 최종 집계: PASS 63 · PARTIAL 1 (V12) · FAIL 0.

> **[EXEC-05 보완]** EXEC-05 최종 집계는 PASS 64 · PARTIAL 0 · FAIL 0이다(V12 PASS, §64·§66).

## 52. PM-F01~F10 처리 결과

| ID | 대상 | 결과 | 근거 |
|---|---|---|---|
| PM-F01 | TECH 전체 분석 | **PASS** | TECH-01·TECH-01B 전문(§38). V13 FAIL 해소 |
| PM-F02 | RD 미분석 본문 전체 확인 | **PARTIAL** | RD-15·16·17·18(+부록)·20·21 전문 + RD-02·11 전문 완료(§39). RD-00·01·03~10·12~14 서술 전문은 부분 |
| PM-F03 | RP·IP·요구사항 추적 보완 | **PASS** | RP 서술부, IP-03·IP-08 전문, 추적성 분류(§40) |
| PM-F04 | 구현 계획 미분석 데이터 | **PASS** | 11개 파일 전수, 325/25 재확인, 요약 필드 불일치 3건(§41) |
| PM-F05 | Core·기술 구조 보완 | **PASS** | 필요 경로 확인, 데이터 의미 대조, CI 분석(§42) |
| PM-F06 | 공식 런 상태기계 통합 영향 | **PASS** | 권한 15, 10개 기준 비교, W01 책임 재정리, 저장 계약, 검증 책임 15(§43) |
| PM-F07 | 141개 변경분 재평가 | **PASS** | 판정 변경 0, 권장 처리·근거 변경 19(§45) |
| PM-F08 | 사용자 결정 후보 정리 | **PASS** | UD-01~10 상태 부여, UD-07 제외, UD-01·04·06 범위 축소(§46) |
| PM-F09 | 승인 마일스톤·단일 작업 원칙 | **PASS** | 병행 제안 삭제, 순차 MS·MS-07 내부 순서, 제외 범위(§47) |
| PM-F10 | 통합 MD 갱신 및 실제 제출 | **PASS**(제출 후 채팅 보고로 확인) | 같은 파일에 보완, 원문 보존, 무결성 검사, 첨부 제출 |

## 53. EXEC-04 최종 판정 및 변경 이력

### 53.1 최종 판정

**PM REVIEW REQUIRED — REVISION-AUDIT-01 EXEC-04 PARTIALLY COMPLETED**

사유:
- PM-F02가 PARTIAL이다. RD-00·01·03·04·05·06·07·08·09·10·12·13·14의 서술 전문(약 30만 바이트)을 이번 실행에서 다 읽지 못했다. 지시서 8.1~8.4 주제는 RD-15~21 본문과 대조했지만, 이 13개 문서를 "전문 분석 완료"로 세지 않았다. 지시서 기준상 필수 영역 하나라도 미완료면 COMPLETED를 쓰지 않으므로 PARTIALLY COMPLETED다.
  > **[EXEC-05 보완]** PM-F02는 EXEC-05에서 PASS로 판정했다(§63·§65). 이 사유는 EXEC-04 당시 기록으로 보존한다.
- 나머지 PM-F01·F03~F10은 PASS다. EXEC-03의 FAIL(V13)과 PARTIAL 6개 중 5개(V11·V15·V17·V33·V47)는 해소했다.
- v0.5 기획서는 접근할 수 없어 대조를 UNVERIFIED로 남겼다(§48). 조건부 항목이라 판정 등급을 바꾸지는 않지만, UD-01~04의 "기존 승인 근거"는 원문 없이 작성된 한계가 있다.
- 핵심 결론(공식 런 상태기계 미연결이 RA-F01~03의 공통 원인, C안 단계적 통합, 저장 경계 일괄 전환)은 바뀌지 않았다. 새 근거로 바뀐 것은 RA3-W01 형태 권장(#246 확장), UD 상태, MS 순차 순서, CI 서술, RA3-F019 문구다.

### 53.2 변경 이력

| 버전 | 일자 | 내용 |
|---|---|---|
| EXEC-03 | 2026-12-21 | 원 보고서(§1~§36, V01~V64). 원문 보존 |
| EXEC-04 | 2026-12-21 | §37~§53 추가. 원문 절에는 "[EXEC-04 보완]" 안내만 추가(§1, §15, §20, §22, §25, §28, §29, §30, §32, §34, §35, §36, 원 V표). 아래 정정 |

EXEC-04 정정 목록 (원문은 지우지 않음):

| # | 원문 위치 | EXEC-03 내용 | EXEC-04 정정 | 근거 |
|---|---|---|---|---|
| 1 | §22.2 RA3-F019 | "F04 '최대 10'은 데이터상 미사용" | 철회. 설계상 동시·전체 최대 4, 10은 예산 상한 | RD-16 §5, RD-18 §9 |
| 2 | §25.1 IMP-052A | "최대 10 표시 용량" | 적 4·아군 4 + 보스·플레이어 본체 | 같음 |
| 3 | §30.2 UD-01 | 사용자 결정(전체) | 개별 공격·공격 없는 턴 종료는 공식 계약. 전체 자동 공격 버튼만 결정 대상 | RD-20 §7.1, RD05-R05 |
| 4 | §30.2 UD-07 | 사용자 결정 | 공식 계약 존재(안내 포함) → 결정 목록에서 제외 | RD-19 §10, RD-20 §4.1·§11.3 |
| 5 | §30.2 UD-09 | Claude 권장: 신규 선행 작업 | PM 검토용 권장: #246 확장 | IP-08 H05 |
| 6 | §15.5·§15.6·§30.1·§32 | RA3-W01 ∥ 전투 화면, 화면 넷 병렬, MS-10 ∥ MS-09, MS-11 ∥ MS-10 | 실행 권장 삭제, 의존성 자료로만 보존. 순차 실행 | PM-F09, 사용자 확정 순서 |
| 7 | §20 | 공식 카탈로그는 내보내기 왕복과 dotnet 테스트로만 확인 | `check_design.py` R17이 공식 카탈로그 게이트·Excel 일치를 검사 | `tools/check_design.py:608~730` |
| 8 | §25.1 IMP-061A | "소환·마법·혼합 전략 정책으로 재정의" | BOT-TEMPO 정의 유지, 전략 축은 RD-21 개정으로 추가 | RD-21 §20.2 |
| 9 | §22.2 RA3-F017 | 레거시 기대값 검사 | 성격 명확화: 공식 데이터는 R17로 검사됨. 문제는 공식 설계 기대값 검사 부재 + 정본 지정 충돌. RP-00 §1은 재기획 확정을 `01` §7 새 D 번호로 옮긴다고 계획했으나 실행되지 않았음 | §42.3, RP-00 §1 |
| 10 | §34 | TECH 0, RD-15~21 미분석, 계획 데이터 4개 미분석 | §50.1로 대체 | §38~§41 |

ID 관리: 기존 발견 42개(RA-F01~04, RA3-F001~F038)와 후보 18개(RA3-W01~W18), UD-01~10은 번호를 바꾸지 않았다. 신규는 발견 RA3-F039~F041, 후보 RA3-W19~W20이다. 철회·병합된 ID는 없다(RA3-F019는 문구 일부만 철회).

### 53.3 재개 정보

- 남은 영역: RD-00·01·03~10·12~14 서술 전문(§50.1). v0.5 기획서(제공 시).
  > **[EXEC-05 보완]** RD 13개 서술 전문은 EXEC-05에서 완료했다(§57). 다음 신규 ID는 발견 RA3-F043부터, 후보 RA3-W21부터다(§69.1).
- 다음 신규 ID: 발견 RA3-F042부터, 후보 RA3-W21부터.
- 이번 실행은 REVISION-DESIGN-01, 공식 문서·GitHub 재편, MS-07 제품 개발에 착수하지 않았다. PM 검토를 기다린다.

무결성 값(줄 수·바이트·SHA-256)은 파일 자신 안에 넣으면 값이 바뀌므로 EXEC-04 채팅 최종 보고에 적는다.


---

# EXEC-05 제한적 최종 감사 보완 (REVISION-AUDIT-01 EXEC-05 LIMITED FINAL AUDIT SUPPLEMENT)

이 아래(§54~§69)는 EXEC-05에서 추가한 내용이다. §1~§53과 원 V표는 그대로 보존했다. 원문 안에는 "**[EXEC-05 보완]**" 표식이 붙은 한 줄 안내만 네 곳(§39.8 끝, §51.2 집계 아래, §53.1 PM-F02 사유 아래, §53.3 남은 영역 아래)에 덧붙였고, 원래 문장은 지우거나 고치지 않았다.

## 54. 승인 범위와 기준선

- 승인: ChatGPT PM 지시 "REVISION-AUDIT-01 EXEC-05 LIMITED FINAL AUDIT SUPPLEMENT"(A안). 범위는 EXEC-04 통합 MD 재사용, RD-00·01·03·04·05·06·07·08·09·10·12·13·14 전문 분석, 그 결과로 생기는 발견·후보·141개 작업 변경분 반영, PM-F02·V12 판정, 같은 MD 갱신·제출이다.
- 금지(지킴): 전체 분석 재시작, 완료된 TECH·RP·IP·PM 분석 반복, Core·Unity 전수 재분석, 공식 데이터 644행 전수 재분석, 141개 전수 재평가, 제품 코드·공식 문서·데이터·구현 계획 수정, 테스트 작성·실행, Unity·빌드·Player 실행, Git 참조 변경(Commit·Push·Fetch·Pull·Checkout 등), GitHub 변경, CI 실행, HOLD 해제, 외부 게시, 후속 작업 자동 착수.
- 허용 범위에서 한 것: 새 RD 근거와 직접 관련된 코드·데이터의 읽기 전용 대조(§57의 "코드·데이터 불일치" 칸에 위치를 적음).
- 기준선 (STEP-00, `git ls-remote`·`git rev-parse`로 확인, 일치):

| 참조 | 커밋 | 트리 |
|---|---|---|
| develop | `9d03bd2adc2ecb92268856eb403b34761ba62004` | `1982203b2d88fcc88ca2b8c58fbdc1f29c520dc5` |
| main | `9d60458e5877d136888f56ea7d19b98e71591424` | `5bfbcf11b2e6d496ca8f863c0e690a9aaff49b04` |

- 읽은 RD 원본: develop `9d03bd2a`의 `docs/redesign/`와 바이트 단위로 같은 사본(읽기 전용).

## 55. EXEC-04 보고서 무결성 (STEP-00)

| 항목 | 지시서 기대값 | 실제 | 판정 |
|---|---|---|---|
| 줄 수 | 2,237 | 2,237 | 일치 |
| 바이트 | 260,382 | 260,382 | 일치 |
| SHA-256 | `afc30e85e650d2994355223493d641b3fdb25fad9f084bad8483a95ea8004b5a` | 같음 | 일치 |

EXEC-04 보고서를 그대로 이어서 갱신했다. EXEC-01 보고서와 사용자 원본은 건드리지 않았다.

## 56. RD 13개 전문 분석 결과 요약

- 대상 13개 모두 전문 확인 완료. 본문·표·예외 규칙·부록 성격의 개정 문단(r1·r2·r3, A-08 삽입, r1-087·r1-033b·r1-cid·r1-nb·r3-rd21 등)·결정 이력 선택지 표·코드 분류표·테스트 관점표·승인 기록을 포함했다.
- 읽기 방법과 잘림 처리: 1차로 각 문서를 처음부터 끝까지 읽었다. 이때 셸 출력이 바이트 단위로 잘려 긴 한국어 줄의 뒷부분(합계 약 8만 6천 자)이 빠진 것을 발견했다. 그래서 80자를 넘는 모든 줄의 76번째 글자 이후를 **문자 단위**로 다시 출력해 확인했다. 그 재출력 일부가 다시 바이트 단위로 잘린 의심 구간(RD-00·01·03·04·05·06·07)은 190번째 글자 이후를 한 번 더 출력해 확인했다. 그래서 13개 문서의 모든 줄을 끝까지 확인했다.
- 결론:
  - 신규 발견 1건(RA3-F042, P3).
  - 기존 발견 근거 보강 22건(20행, ID 유지).
  - 작업 후보: 신규 0건, 범위 확대 1건(RA3-W20), 근거 보강 3건(W01·W09·W18).
  - 141개 작업: 판정 변경 0, 근거·권장 보강 3행.
  - 상태기계: 충돌 0.
  - 사용자 결정: 해소 0, 근거 보강 3건(UD-02·06·08).
- 공식 런 상태기계 결론(C안: `OfficialRunCheckpointSession` 단계적 통합, RA3-W01 = #246 확장, IP-08 H05, Run v4 / Profile v3)과 충돌하는 RD 문장은 없었다. 오히려 13개 문서가 모두 같은 두 계약을 되풀이한다. 하나는 "비상 중단 = 정산·보상·저장·메타 없음 + 전투 진입 체크포인트 보존 + 새 세션 재시도"이고, 다른 하나는 "종료 키당 정상 정산 1회"다(RD01-B02, RD05-S01·S04, RD07-C16, RD08-J08, RD-09 §8, RD-10 D02·§10, RD-12 §8·J01, RD-13 §4·§5).

## 57. 문서별 커버리지와 분석 기록

### 57.1 커버리지 표

| 문서 ID | 실제 경로 (develop `9d03bd2a`) | 전문 확인 여부 | 확인 범위 | 신규 근거 | 기존 분석 변경 | 최종 판정 |
|---|---|---|---|---|---|---|
| RD-00 | `docs/redesign/RD-00_전체_세부_설계_계획.md` | 예 | 1~808행 전부 (+80자 초과 줄 뒷부분 재확인) | §8·§10 #5 A-10 선행 조건, l.748 "A-09·A-10 사용자 승인 후 개발 착수" | F017 근거 보강 | 전문 분석 완료 |
| RD-01 | `docs/redesign/RD-01_전투_판정_및_사건_목록_설계.md` | 예 | 1~575행 전부 | RD01-E08·E09 사건 재생 후 스냅숏 동기화, B02·§6.3 비상 중단 재시도 | F031·F001/W01 근거 보강 | 전문 분석 완료 |
| RD-03 | `docs/redesign/RD-03_공통_설계_전제.md` | 예 | 1~167행 전부 | §8 Cards_Text 재사용 계획, l.128 화면별 로딩 → RD-20 통일 | F007·F037 근거 보강 | 전문 분석 완료 |
| RD-04 | `docs/redesign/RD-04_전장_적_대기열_보스_구조_설계.md` | 예 | 1~852행 전부 | l.464 RD-20에 "다음 턴부터 행동" 표시 이관, RD04-A04 WaitingReplace 제거, l.241 공식 편성 활성 2기 | **F042 신규**, F024·F019 근거 보강 | 전문 분석 완료 |
| RD-05 | `docs/redesign/RD-05_공격_반격_사망_다회공격_턴_교착_설계.md` | 예 | 1~1339행 전부 | A-03·RD05-L03~L10 전투 중 포기, U05-12 깊이 33 비상 중단, 보스 본체 사망 승리 | F001/W01·F032·RA-F04 근거 보강 | 전문 분석 완료 |
| RD-06 | `docs/redesign/RD-06_도발_적_행동_행동_예고_적_AI_설계.md` | 예 | 1~576행 전부 | I01~I03 예고 대상·예상 피해, §18 RD-20 이관(대상 변경·차단 예정 표시), §17.2 정본 정정 A-10 | RA-F04·F017 근거 보강, W20 범위 확대 | 전문 분석 완료 |
| RD-07 | `docs/redesign/RD-07_카드_순환_크리스탈_카드_타입_키워드_설계.md` | 예 | 1~728행 전부 | Y07 문구 키(Cards_Text), Y04 Level 숨김, K01 시작 크리스탈 3, C16 비상 중단 | F007·F024 근거 보강 | 전문 분석 완료 |
| RD-08 | `docs/redesign/RD-08_희생_토큰_회복_부활_설계.md` | 예 | 1~588행 전부 | S01·F38 직접 희생 명령 제거, §18 RD-20 이관(희생·부활 대상, 예약 칸 표시) | F024·F006·F025 근거 보강 | 전문 분석 완료 |
| RD-09 | `docs/redesign/RD-09_융합_진화_설계.md` | 예 | 1~245행 전부 | E05 진화 표시 이관, 코드 분류표(레거시 FusionSystem REPLACE), U09-7 RD 번호 확정·D 번호는 A-10 | F029·F005·F017 근거 보강 | 전문 분석 완료 |
| RD-10 | `docs/redesign/RD-10_버프_디버프_저주_상태_수명_설계.md` | 예 | 1~281행 전부 | D04 정화, §14 CID1 표 "IMP-087 … 구현 미착수" 정지 기록 | F009·F022/W18 근거 보강 | 전문 분석 완료 |
| RD-12 | `docs/redesign/RD-12_보상_상점_이벤트_설계.md` | 예 | 1~323행 전부 | S02 승리 회복 3, R03 TOP 필수, §6 상점, §7.2 이벤트 8종, U12-17 성소 제외 | F003·RA-F02·RA-F01·F024 근거 보강 | 전문 분석 완료 |
| RD-13 | `docs/redesign/RD-13_클래스_해금_난이도_런_결과_설계.md` | 예 | 1~251행 전부 | C01~C03 순차 해금, S01·S02 종료 키·영수증·새 런 차단, 코드표 REPLACE | F008·F010·F027 근거 보강 | 전문 분석 완료 |
| RD-14 | `docs/redesign/RD-14_밸런스_기준_및_기존_콘텐츠_재사용_설계.md` | 예 | 1~228행 전부 | §8.2 RULE-GREEDY v1·v4 역사 재현용, l.78·136 제품 턴 상한 금지, l.137 개발자 플레이 기록 | F020·F032·F031 근거 보강 | 전문 분석 완료 |

전체 RD 커버리지(누적): RD-19·RD-22는 EXEC-03에서 전문 분석, RD-02·11·15·16·17·18(+부록)·20·21은 EXEC-04에서 전문 분석, 위 13개는 EXEC-05에서 전문 분석했다. **RD-00~22 23개 + RD-18 부록 전부 전문 분석 완료, 미완료 0.**

### 57.2 문서별 분석 기록

각 항목 순서: 책임 / 핵심 규칙 / 기존 근거 / 신규 계약 / 발견 일치 / 오류·누락 / 코드·데이터 불일치 / 개정 계획 영향 / Issue·후보 영향 / 향후 검증.

**RD-00 전체 세부 설계 계획**
- 책임: RD 22개 분할·의존 순서, RP-06 F01~F114·X01~X35 배정, 레거시 구성요소 처리(§7), 사용자 결정 A-01~A-10(§8), Post-MVP 범위(§9), 개발 착수 기준(§10), 진행률(§11), 문서 관리(§14).
- 핵심 규칙: §10 #5 "A-10: 설계를 `docs/design`·Excel 정본과 D 번호로 반영한 뒤 개발", #8 A-09. l.748 "다음 단계는 `main` 병합 검토 및 구현 계획 수립 대기(A-09·A-10 사용자 승인 후 개발 착수)".
- 기존 근거: §22 RA3-F017(정본 충돌), §42.3.
- 신규 계약: 없음(계획 문서).
- 발견 일치: F017. §7의 TurnFlow 재설계(F004), Consumables 제거(F024), SO 426개 제거 검토(W03), uGUI 재설계(F026)와 일치. §9 분기 맵 Post-MVP는 F018·UD-05와 일치.
- 오류·누락: A-10 완료 기록이 없다. `docs/pm`·`docs/implementation`·`docs/design`에서 A-10 완료 검색 0건(IP-08의 "DATA-10"은 다른 항목). 그런데도 MS-01~06은 개발됐다. §11 승인일 칸 일부 공란(RD-08~12)은 문서 정리 수준이라 발견으로 올리지 않는다.
- 코드·데이터 불일치: 해당 없음(계획).
- 개정 계획 영향: REVISION-DESIGN-01에서 A-10의 처리(실행·대체·폐기)를 명시해야 한다. F017·UD-08의 입력.
- Issue·후보 영향: W05(정본 체계 정리) 근거 보강.
- 향후 검증: A-10 처리 결정 뒤 `01` §7 D 번호 반영 여부.

**RD-01 전투 판정 및 사건 목록**
- 책임: 판정 단위(JU), 4단계 판정, 사건 목록 공통 필드(순번·원인·근원), 레거시 엔진 적합성, 예산 1000/500/32/20, 비상 중단 보호, 결정성, TP-01~TP-11.
- 핵심 규칙: B02 비상 중단 시 정산·보상·저장·메타 없음, 전투 진입 체크포인트 보존·재시도. E08·E09 UI는 사건 목록을 재생한 뒤 정착 스냅숏에 동기화.
- 기존 근거: §39(RD-02 소유 구분), §43.
- 신규 계약: 없음(EXEC-04가 RD-02·20 쪽에서 확인한 계약의 원천 확인).
- 발견 일치: Core는 일치(`JudgmentRecorder.cs`, `JudgmentUnitContract.cs`, `CoreActions.cs:256` 상호 피해 한 행동, `MaxTurnCount`는 측정 가드, `EmergencyErrorContractTests`).
- 오류·누락: 없음.
- 코드·데이터 불일치: UI에 사건 수신부가 없어 스냅숏만 다시 그림(EXEC-04 §42 확인) → E08·E09 미충족. l.334 사건 표시 이관.
- 개정 계획 영향: 없음.
- Issue·후보 영향: F031/W09(기능 전투 로그), F001/W01(비상 중단 재시도도 공식 체크포인트 세션 책임) 근거 보강.
- 향후 검증: W09 구현 뒤 사건 순번 표시와 스냅숏 일치.

**RD-03 공통 설계 전제**
- 책임: 정본·데이터 원칙, ID 규약(정적·인스턴스·노드 고유 ID), 카드 표시(Level·Rarity 숨김), 클래스 권한, 문자열 키(§8), 이미지 조회 단일점(§9), 저장 수명, 결정성·테스트 전제, 재사용 표, RD-04~17 체크리스트.
- 핵심 규칙: §8 "기본 한국어 문구는 Cards_Text의 기존 카드 ID별 이름·텍스트 활용". l.128 화면별 데이터 로딩은 RD-20에서 하나로 통일.
- 기존 근거: F007, F037, F018.
- 신규 계약: 없음.
- 발견 일치: F007·F037·F018.
- 오류·누락: §8 계획 경로는 공식 ID에 닿지 않는다. 공식 CardDef 182개 ID와 레거시 Cards_Text 36행·Cards_Master의 ID 겹침이 0이다(읽기 전용 대조).
- 코드·데이터 불일치: `RunMapView.cs:790~797` CardLine이 레거시 `_loaded`·`_texts`만 조회 → 공식 카드는 상점·덱 줄에 수치·문구가 비어 나온다.
- 개정 계획 영향: REVISION-DESIGN-01에서 RD-03 §8의 문구 원천을 공식 텍스트 표로 바꿔야 한다(F007·W04).
- Issue·후보 영향: #235(IMP-050C)·W04 근거 보강. 판정 변경 없음.
- 향후 검증: 공식 텍스트 표 도입 뒤 182개 ID 문구 누락 0.

**RD-04 전장·적 대기열·보스 구조**
- 책임: 4+4 칸, 플레이어·보스 본체 칸 밖, 숨은 대기열 A/Q/R/K, 즉시 충원, 행동 자격(U04-1 등장 적은 다음 라운드부터), 보스 하수인 min(N,K)(U04-2), 공통 대상 모델, 승리 조건, 재사용 23행, T-01~T-35, r1-087 공식 편성 예외.
- 핵심 규칙: RD04-A04 만석 교체 대기(WaitingReplace) 제거. l.241 공식 편성은 활성 2기만 배치하고 대기열 유지. l.464 RD-20에 "등장 적의 '다음 턴부터 행동' 표시" 이관.
- 기존 근거: F014, F019(EXEC-04 정정), F013.
- 신규 계약: 없음.
- 발견 일치: F014·F019 정정 결과와 일치.
- 오류·누락: l.464 이관이 RD-20에 실리지 않았다. RD-20 l.416은 "등장 연출"만 있고 "행동 대기·행동 자격·다음 라운드" 표시는 검색 0건 → **RA3-F042**.
- 코드·데이터 불일치: `BattleScreenView.cs:615`는 `IntentLabel`이 있을 때만 예고를 표시 → 막 등장한 적과 행동할 적을 구분하지 못한다. `BattleScreenSession.cs:66,183,355,399,426`·`BattleScreenView.cs:615`의 "[교체 대상]" 경로는 레거시 전투에서 아직 노출(F024).
- 개정 계획 영향: RD-20 보완(REVISION-DESIGN-01): 등장 적 행동 대기 표시.
- Issue·후보 영향: #238·W20 범위 확대.
- 향후 검증: 대기열 충원·보스 소환 직후 표시가 다음 라운드까지 유지되는지.

**RD-05 공격·반격·사망·다회 공격·턴·교착**
- 책임: 라운드·JU 단계, 공격(K01), 공격 횟수(N), 상호 피해(C), 피해식(D), 광역(W), 사망(X), 충원 순서(F), 종료(V), 적 행동(T), 전투 중 포기(L, A-03), 예산(B, U05-12), 비상 중단(S), 사건(E), 재사용 29행, T5-01~77, U05-1~17.
- 핵심 규칙: 30턴 제한 제거, 교착 규칙 없음, 탈출은 전투 중 포기(A-03, `RunFlow.Forfeit` 재사용, l.1162). 트리거 깊이 33이면 비상 중단(U05-12). 보스 본체 사망 = 승리, 동시면 패배 우선.
- 기존 근거: F032, RA-F04, F001.
- 신규 계약: 없음.
- 발견 일치: Core 일치(`QueueProcessor.cs:77~80` depth>32 → EmergencyCleanup, `BattleScreenSession` MaxTurn 0).
- 오류·누락: 없음.
- 코드·데이터 불일치: 전투 중 포기가 레거시 경로로만 동작한다(`BattleScreenView.cs:155` → `RunMapView.cs:134` OpenPause → `:319~` ConfirmForfeit의 레거시 RunSave·RunFlow·CaptureSettlement). EXEC-03 RP 표 F96 "?"는 "△(레거시 경로)"로 확인된다.
- 개정 계획 영향: 없음.
- Issue·후보 영향: W01(#246 확장)의 TryForfeit·비상 중단 재시도 책임 근거 보강.
- 향후 검증: W01 뒤 전투 중 포기가 공식 세션 결과 1회로 기록되는지(RD05-L10, T5-76).

**RD-06 도발·적 행동·행동 예고·적 AI**
- 책임: 도발 P01~P09, 직접 공격 필터 F01~F06, 대상 규칙 A01~A04, 행동 자격·순서 O01~O05, 예고 I01~I03, 불일치 M01~M04, 차단 B01~B07, 범위 W01~W02, 결정성, 사건, 복원, 코드 19행, T6-01~33, U06-1~5.
- 핵심 규칙: 모든 행동 예고(F31), 예고에 대상·예상 피해·소환 N. 대상 변경 시 재선택·사건 기록, 예고 재생성 없음. 행동 차단 시 "행동 불가" 예고.
- 기존 근거: RA-F04, F040.
- 신규 계약: 없음.
- 발견 일치: RA-F04.
- 오류·누락: §17.2 D-28·D-29·D-48 정본 정정을 A-10에 미룸 → F017 사례 추가.
- 코드·데이터 불일치: `BattleScreenView.cs:615` 라벨+종류만, 대상·예상 피해·대상 변경 예정·차단 예정 표시 없음.
- 개정 계획 영향: 없음(RD-20이 이미 받음).
- Issue·후보 영향: #238·W20에 예고 대상·변경 예정·차단 예정 표시를 넣는다.
- 향후 검증: T6-10~12·17·19·31·32의 표시 대응.

**RD-07 카드 순환·크리스탈·카드 타입·키워드**
- 책임: 카드 영역 Z01~Z06, 출신 3종, 불변 V01~V06, 순환 C01~C16, 타입 Y01~Y07, 크리스탈 K01~K08, 사용 JU U01~U06, Exhaust·Ethereal·Echo, 복합 G01~G03, 경계 B01~B03, 코드 28행, T7-01~40, U07-1~5.
- 핵심 규칙: 카드 타입 3종(Y01), 시작 크리스탈 모든 클래스 3(K01, `StartCrystal` 미사용 l.200), Level·Rarity 판정 미사용(Y04), 문구 키(Y07), 비상 중단 C16.
- 기존 근거: F007, F024.
- 신규 계약: 없음.
- 발견 일치: `ClassSelection.cs:167` 시작 크리스탈 = DefaultMaxCrystal 3, BossCurses 제거, Echo 구현(CardPlay·RuntimeDeck·TurnFlow) → 일치.
- 오류·누락: 없음.
- 코드·데이터 불일치: 레거시 경로의 "Lv" 표시(`BattleScreenView.cs:481` 레거시 융합 모달, `RunMapView.cs:796`) → F024. EXEC-03 RP 표 F56 "?" → "△(레거시 경로만)".
- 개정 계획 영향: Y01 타입 3종 고정 → UD-02 함정(Trap) 독립 유형은 A-08급 변경임을 명시(§62).
- Issue·후보 영향: W03(레거시 제거)·W04 근거 보강.
- 향후 검증: 공식 카드 경로에서 Level·Rarity 노출 0.

**RD-08 희생·토큰·회복·부활**
- 책임: 전용 능력 소유표·G1~G4, 희생 S01~S14(U08-1), 사망 종류, 토큰, 회복(H), 부활(V·R·Z, U08-2·3), R3-E 한도, JU·결정성, 코드 20행, T8-01~42.
- 핵심 규칙: 직접 희생 명령·버튼 없음(S01·F38), 희생 공통 크리스탈 없음(F37), 만석 희생 소환 칸 예약(S13), 부활 = 사망 표식 + 버린 더미.
- 기존 근거: F024, F006, F025.
- 신규 계약: 없음.
- 발견 일치: Core 거부 경로(`BattleScreenSession.cs:516,519` SacrificeGain 0, TrySacrifice false)와 규칙 일치.
- 오류·누락: 없음.
- 코드·데이터 불일치: UI에 희생 키 S와 "희생\nCrystal +gain" 모달 잔존(`BattleScreenView.cs:168, 410~421`) → F024(기재됨).
- 개정 계획 영향: 없음.
- Issue·후보 영향: #240(IMP-054A) 희생·부활 대상 선택·예약 칸 표시(§18 RD-20 이관) 근거 보강.
- 향후 검증: T8-04·06·07·08·41 화면 대응.

**RD-09 융합·진화**
- 책임: 권한(§2), 융합 F01~F10(U09-1·2), 결과 수명 L01~L05(U09-3), 진화 E01~E05(U09-4~7), 사건·RD-19 인계, 코드 10행, T9-01~24.
- 핵심 규칙: 융합은 전투 한정(F109), 진화는 라운드 종료 단계 9, 활성화 라운드 미계수(U09-7, Issue #168 위임 결정 근거 l.189).
- 기존 근거: F029, F005, F024.
- 신규 계약: 없음.
- 발견 일치: F029·F005.
- 오류·누락: U09-7을 RD 번호로 확정하고 D 번호는 A-10으로 미룸 → F017 사례 추가.
- 코드·데이터 불일치: UI 진화 단계·진행도 표시 0건(E05 이관 미충족, F029). 레거시 FusionSystem(전 클래스·영구 덱 변경)은 코드표 REPLACE 대상(F005).
- 개정 계획 영향: 없음.
- Issue·후보 영향: #241(IMP-054B)·#238 근거 보강.
- 향후 검증: T9-12~15 진행도 표시.

**RD-10 버프·디버프·저주·상태 수명**
- 책임: 분류·수명 8종, S01~S03, 턴·지속 피해·Shield, 차단 A01~A02, 노드 버프 B01~B04(70/25/5), 층 디버프 D01~D04(CID1, 성전 압박 예외), 보스 전용, 저주 C01~C03, 사건·복원, 코드 12행, T10-01~30.
- 핵심 규칙: D02 정상 정산 1회·비상 중단 시 후보 폐기, D04 휴식 정화 1개, 성전 압박은 다음 전투부터.
- 기존 근거: F009, F022, F040.
- 신규 계약: 없음.
- 발견 일치: 성전 압박 런타임 존재(`Core/AI/OfficialEnemyRuntime.cs`, `RunPersistentEffects.cs`, 테스트 `OfficialCombatRuntimeTests.cs:90`) → #347 완료 판정과 일치.
- 오류·누락: §14 CID1 표(l.263)와 개정 기록(l.280)에 "IMP-087 … 구현 미착수"가 남아 있다. #347은 완료(MS-05)이고 코드·테스트가 있다 → 설계 문서의 정지된 상태 기록.
- 코드·데이터 불일치: 위 기록 불일치(문서 쪽).
- 개정 계획 영향: REVISION-DESIGN-01에서 상태 문구 정리(F022·W18 계열).
- Issue·후보 영향: #347 KEEP 유지(§62). W18 범위에 "RD 문서 안의 구현 상태 문구" 정리를 덧붙인다(새 ID 없음).
- 향후 검증: 없음(문서 정리).

**RD-12 보상·상점·이벤트**
- 책임: 전투·보스 보상(R01~R03), 유물 L01~L03, 정산 순서 S01, 승리 회복 S02, 골드, 상점 3/1/1, 이벤트 8종(PACKAGE-05), 특수 전투, 결정성, 코드 14행, T12-01~34, U12-1~18.
- 핵심 규칙: 승리 회복 min(3, 결손), TOP 선택 필수, 상점 제거 1회, 영구 런 덱 0장 = 패배, 성소·무료 융합권 MVP 제외(U12-17, l.127).
- 기존 근거: F003, RA-F01, RA-F02, F024.
- 신규 계약: 없음.
- 발견 일치: 전부 일치.
- 오류·누락: 없음.
- 코드·데이터 불일치: 레거시 ShopFlow·이벤트·성소(EXEC-03 기재) 그대로.
- 개정 계획 영향: 없음.
- Issue·후보 영향: #243·#244·W20(제단 HP 8 경고 기재됨). 변경 없음.
- 향후 검증: T12-20~22·30·34.

**RD-13 클래스 해금·난이도·런 결과**
- 책임: 순차 해금 C01~C03(NEU 표시만), 난이도 D01~D03(DIFF.NORMAL), 종료 경로 §4, 정산 S01~S02, 결과 항목 §6(U13-7·8), 영구 기록·업적 §7, 코드 14행, T13-01~30.
- 핵심 규칙: 종료 키·영수증 1회 확정, 미완료 정산 중 새 런 시작 차단, 기존 업적 12종 중 2종만 우선 후보.
- 기존 근거: F008, F010, F027, F024.
- 신규 계약: 없음.
- 발견 일치: 코드표 4·5·6·11 REPLACE가 F008·F010의 정면 근거.
- 오류·누락: 없음.
- 코드·데이터 불일치: 레거시 MetaProgression·업적 수치(EXEC-03 기재).
- 개정 계획 영향: 없음.
- Issue·후보 영향: W01(#246 확장)·#245·#236 근거 보강. UD-06에 통계·업적 공식 계약 범위 추가.
- 향후 검증: T13-19·20(새 런 덮어쓰기 차단).

**RD-14 밸런스 기준·기존 콘텐츠 재사용**
- 책임: A-02 클래스별 30~45%(봇), 지표, 정체성, 층, 예산(승리 회복·골드 400/88·가격), 재사용(U14-6), 검증(§8), DL-HBE v1 전환, T14-01~28.
- 핵심 규칙: RULE-GREEDY v1·v4는 역사 재현용, 새 정책은 별도 ID(l.133). 제품 턴 상한·교착 강제 패배 금지(l.78·136). 개발자 플레이 결과를 전체 사용자 승률로 일반화하지 않음(l.137).
- 기존 근거: F020, F032, F031.
- 신규 계약: 없음.
- 발견 일치: 전부 일치.
- 오류·누락: 없음.
- 코드·데이터 불일치: 시뮬레이터 레거시 전용(`RunSimulator.cs:39`, F020).
- 개정 계획 영향: 없음.
- Issue·후보 영향: #250·#251·W06 근거 보강.
- 향후 검증: MS-08.

## 58. 발견 신규·변경

### 58.1 신규 발견

**RA3-F042 — 등장 적의 "다음 턴부터 행동" 표시가 RD-20 계약에 없고 제품에도 없음**
- 관련 기능: 전투 HUD·적 예고, 대기열 충원·보스 소환
- 현상: 라운드 중 충원·소환으로 들어온 적은 그 라운드에 행동하지 않는다(U04-1, RD05-R09·R12). 하지만 화면은 이 적과 행동할 적을 구분해 보여 주지 않는다.
- 공식 계약: RD-04 l.464 "RD-20: 등장 적의 '다음 턴부터 행동' 표시" 이관. RD-20에는 l.416 "등장 연출"만 있고, 행동 대기·자격 표시 조항이 없다(검색 0건). RD-22 정합성 검증에서 빠진 이관이다.
- 실제 구현: `UI/BattleScreenView.cs:615`는 `IntentLabel`이 비어 있지 않을 때만 `IntentLabel (Intent)`를 출력한다. 행동 대기 표시는 없다.
- 관련 Issue: #238(IMP-052B)
- 근본 원인: 설계 이관 누락(DESIGN-GAP) + R3(UI가 Core 정보를 다 넘기지 않음)
- 영향: 플레이어가 위협을 잘못 셈. 판정은 Core가 맞게 처리하므로 손실은 정보 부족에 그친다.
- 우선순위: P3 (감사자 판단) / 근거 수준: DESIGN-GAP + CONFIRMED-STATIC
- 기존 발견과의 관계: RA-F04·RA3-F040과 같은 "표시 계약 공백" 묶음
- 수정 후보: RA3-W20 범위 확대(신규 후보 아님), REVISION-DESIGN-01 RD-20 보완 입력
- 향후 검증: 대기열 충원·보스 하수인 소환 직후 표시, 다음 라운드 시작 때 해제

### 58.2 기존 발견 근거 보강 (ID·판정·우선순위 유지)

| 발견 | 새 근거 (RD) | 코드·데이터 대조 | 변경 내용 |
|---|---|---|---|
| RA-F01 | RD-12 §7.2 이벤트 8종 공식 확정 | — | 근거 추가 |
| RA-F02 | RD-12 §6 상점 3/1/1·제거 1회, 코드표 REPLACE | — | 근거 추가 |
| RA-F04 | RD-05 보스 본체 사망 승리, RD-06 I01~I03·§18(대상·변경·차단 예정 표시) | `BattleScreenView.cs:615` | 근거 추가, 표시 범위 구체화 |
| RA3-F001 | RD01-B02·§6.3 재시도, RD-05 A-03·L03~L10 전투 중 포기 | `RunMapView.cs:134, 319~` 레거시 포기 | 근거 추가. EXEC-03 RP 표 F96 "?" → △(레거시) |
| RA3-F003 | RD-12 S02·R03 | — | 근거 추가 |
| RA3-F005 | RD-09 코드 분류표(레거시 FusionSystem REPLACE) | — | 근거 추가 |
| RA3-F006 / F025 | RD-08 §18 RD-20 이관(희생·부활 대상, 예약 칸) | — | 근거 추가 |
| RA3-F007 | RD-03 §8, RD07-Y07(Cards_Text 재사용 계획) | 공식 CardDef 182 ∩ Cards_Text·Cards_Master = 0, `RunMapView.cs:790~797` | 근거 강화(계획 경로가 공식 ID에 닿지 않음) |
| RA3-F008 / F010 | RD-13 코드표 4·5·6·11 REPLACE | — | 근거 추가 |
| RA3-F009 | RD-10 D04 정화 | — | 근거 추가 |
| RA3-F017 | RD-00 §8·§10 #5·l.748 A-10 선행 조건 미완료, RD-06 §17.2·RD-07 §20.4·RD-09 U09-7이 정본 정정을 A-10에 미룸 | A-10 완료 기록 0건 | 근거 강화 |
| RA3-F019 | RD-04 l.241 공식 편성 활성 2기 | — | EXEC-04 정정과 일치 확인 |
| RA3-F020 | RD-14 §8.2(l.133) | `RunSimulator.cs:39` | 근거 추가 |
| RA3-F022 | RD-10 §14 l.263·280 "IMP-087 … 구현 미착수" 정지 기록 | #347 완료, 코드·테스트 존재 | 근거 추가(문서 상태 기록 드리프트) |
| RA3-F024 | RD04-A04 WaitingReplace 제거, RD07-Y04 Level 숨김, RD08-S01 희생 명령 없음, RD-12 U12-17 성소 제외 | `BattleScreenSession.cs:66,183,355,399,426`, `BattleScreenView.cs:168, 410~421, 481, 615`, `RunMapView.cs:796` | 근거 추가. EXEC-03 RP 표 F56·F58 "?" → △(레거시 경로) |
| RA3-F027 | RD-13 S02·T13-19·20 | — | 근거 추가 |
| RA3-F029 | RD-09 E05 | UI 진화 표시 0건 | 근거 추가 |
| RA3-F031 | RD01-E08·E09·l.334, RD-14 l.137 | UI 사건 수신부 0 | 근거 추가 |
| RA3-F032 | RD-05 A-03(교착 규칙 없음, 포기로 탈출), RD-14 l.78·136(제품 턴 상한 금지) | `BattleLimits.MaxTurnCount`는 측정 가드 | 공식 근거 확정. P2·빈도 UNVERIFIED 유지 |
| RA3-F037 | RD-03 l.128 화면별 로딩 → RD-20 통일 | `RunMapView.cs:613~624` | 근거 추가 |

철회·병합된 발견: 없음.

### 58.3 RA-F01~04와 상태기계 점검 결과

- RA-F01~03: RD-12·13이 공식 이벤트·상점·정산 계약을 다시 확인해 준다. 공통 원인(공식 런 상태기계 미연결, RA3-F001)과 해법(C안, W01 = #246 확장, H05)은 바뀌지 않는다.
- RA-F04: RD-05·06이 보스 승리 판정과 예고 표시 내용을 정한다. Core는 맞고 화면이 빠졌다는 결론은 그대로다.
- 상태기계: 13개 RD 어디에도 `OfficialRunCheckpointSession` 단계적 통합, Run v4 / Profile v3, 저장 경계 일괄 전환과 충돌하는 문장이 없다. RD-13 §5의 종료 대기·종료 완료·진행 구분과 RD-10 D02·RD-12 J01의 종료 키 1회 정산은 EXEC-04 §43 권한표와 일치한다. **상태기계 결론 변경 없음.**

## 59. 작업 후보 신규·변경

| 후보 | 변경 | 내용 | 근거 발견 |
|---|---|---|---|
| RA3-W20 | **범위 확대** (ID 유지) | 기존 표시 계약에 추가: ① 등장 적 "다음 턴부터 행동" 표시 ② 적 예고의 대상·예상 피해·대상 변경 예정·행동 차단 예정 표시(RD-06 I01~I03·§18). 대상 Issue는 그대로 #238 | F042, RA-F04 |
| RA3-W01 | 근거 보강 | 전투 중 포기(RD05-L03~L10)·비상 중단 재시도(RD01-B02)를 공식 세션으로 옮기는 책임을 명시. 형태(#246 확장)는 그대로 | F001 |
| RA3-W09 | 근거 보강 | RD01-E08·E09(사건 재생 후 동기화)가 기능 전투 로그의 공식 근거 | F031 |
| RA3-W18 | 근거 보강 | RD 문서 안 구현 상태 문구(RD-10 §14 IMP-087) 정리를 범위에 포함 | F022 |

신규 후보: 없음(RA3-W21은 쓰지 않았다). 철회·병합: 없음. 신규 Issue 필요 후보 수는 EXEC-04와 같다. 수량은 확정하지 않는다.

## 60. 기존 141개 작업 변경분

141행 원표(§25.1)와 EXEC-04 변경표(§45)는 그대로 둔다. 새 RD 근거가 닿는 행만 적었다. **판정이 바뀐 행은 0개다.** 집계는 그대로 유지한다: 완료 93(KEEP 87·MODIFY 6), 미완료 48(KEEP 2·MODIFY 43·REPLACE 3).

| Issue / IMP | 기존 판정 | 변경 판정 | 변경 사유 | RD 근거 절 | 발견 | MS 영향 | 의존성 영향 |
|---|---|---|---|---|---|---|---|
| #238 / IMP-052B | MODIFY | MODIFY | 완료 조건에 등장 적 행동 대기 표시, 예고 대상·예상 피해·대상 변경 예정·차단 예정 표시 추가 권장 | RD-04 l.464, RD-06 I01~I03·§18, RD-20 l.416 | F042, RA-F04, F040 | MS-07 유지 | 변화 없음(#246(+W01) 이후 권장 유지) |
| #240 / IMP-054A | MODIFY | MODIFY | 희생·부활 대상 선택과 예약 칸 표시의 공식 이관 근거 추가 | RD-08 §18, S13 | F006, F024, F025 | MS-07 유지 | 변화 없음 |
| #347 / IMP-087 | KEEP (완료, MS-05) | KEEP | RD-10 §14의 "구현 미착수" 문구는 옛 기록. 완료는 코드·테스트로 확인. 완료 이력 보존, 재개 없음 | RD-10 §14 l.263·280 | F022 | 없음 | 없음 |

## 61. 공식 런 연결 영향

- 바뀐 것 없음. C안(`OfficialRunCheckpointSession` 단계적 통합), RA3-W01 = #246 확장, IP-08 H05, Run v4 / Profile v3, MS-07 내부 순서(§47)를 유지한다.
- 보강: W01의 완료 조건에 전투 중 포기와 비상 중단 재시도가 공식 세션 경로를 지나야 한다는 RD 근거(RD01-B02, RD05-L03~L10, RD07-C16, RD08-J08)를 붙인다. 저장 v5는 여전히 확정하지 않는다(§43.4).

## 62. 사용자 결정(UD) 변경

해소된 UD는 없다. UD-01~10 번호와 상태는 그대로이고, 근거만 보강한 항목은 아래와 같다.

| UD | 기존 상태 | 변경 후 상태 | 보강 내용 |
|---|---|---|---|
| UD-02 함정 | USER DECISION REQUIRED | 같음 | RD07-Y01·RP-06 F105가 카드 타입을 3종으로 고정한다. 그래서 독립 Trap 유형(대안 B)은 A-08급 기획 변경이 된다. 대안 A(스킬 + 지연 발동 키워드)는 타입 고정과 충돌하지 않는다 |
| UD-06 튜토리얼·도감·통계 | OFFICIAL CONTRACT EXISTS(일부) + USER DECISION REQUIRED | 같음 | RD-13 §6(결과 통계 항목, U13-7·8)·§7(영구 기록·업적)이 통계·업적의 공식 계약. 남은 결정은 도감·튜토리얼 범위 |
| UD-08 정본 체계 | USER DECISION REQUIRED | 같음 | RD-00 §10 #5·l.748 A-10(설계의 `docs/design`·D 번호 반영 후 개발)이 완료되지 않은 채 MS-01~06이 진행됨 |

나머지 UD-01·03·04·05·07·09·10은 새 근거가 없어 그대로다.

## 63. PM-F02 최종 판정

- 정의: RD 미분석 본문 전체 확인.
- EXEC-04 판정: PARTIAL (RD-00·01·03~10·12~14 13개 서술 전문 부분).
- EXEC-05 처리: 13개 전부 전문 확인(§57). 1차 열람의 출력 잘림을 발견하고 긴 줄 뒷부분을 문자 단위로 다시 확인해 모든 줄을 끝까지 읽었다(§56).
- 판정: **PASS**.

## 64. V12 최종 판정

- 원래 정의(원 V표 l.1322): "V12 | RD-00~22 전체 분석".
- 판정 기준: RD-00~22 23개(+RD-18 부록)를 모두 전문 분석했는가. PM-F02 결과를 그대로 옮기지 않고, 원 정의에 따라 문서 23개를 하나씩 확인했다.

| 실행 | 전문 분석 문서 |
|---|---|
| EXEC-03 | RD-19, RD-22 |
| EXEC-04 | RD-02, RD-11, RD-15, RD-16, RD-17, RD-18 + 부록, RD-20, RD-21 |
| EXEC-05 | RD-00, 01, 03, 04, 05, 06, 07, 08, 09, 10, 12, 13, 14 |
| 합계 | 23 / 23 + 부록, 미분석 0 |

- 판정: **PASS**.

## 65. PM-F 집계

| ID | EXEC-04 | EXEC-05 |
|---|---|---|
| PM-F01 | PASS | PASS |
| PM-F02 | PARTIAL | **PASS** (§63) |
| PM-F03 | PASS | PASS |
| PM-F04 | PASS | PASS |
| PM-F05 | PASS | PASS |
| PM-F06 | PASS | PASS |
| PM-F07 | PASS | PASS (EXEC-05 변경분 3행 추가, 판정 변경 0, §60) |
| PM-F08 | PASS | PASS (UD 근거 보강 3건, §62) |
| PM-F09 | PASS | PASS |
| PM-F10 | PASS | PASS (같은 MD 갱신·제출, 채팅 보고로 확인) |

EXEC-05 집계: **PASS 10 · PARTIAL 0 · FAIL 0.**

## 66. V 집계

V12만 PARTIAL → PASS로 바뀌었다. 나머지 63개는 EXEC-04 판정(§51)을 그대로 둔다. 새 근거로 다시 평가할 필요가 생긴 다른 항목은 없었다(V58·V59·V64는 이번 실행에서도 지켰다: Git 참조 변경 없음, 테스트·Unity·빌드·Player 실행 없음, 후속 자동 착수 없음).

EXEC-05 집계: **PASS 64 · PARTIAL 0 · FAIL 0.**

## 67. 보존 점검

| 항목 | 기대 | 결과 |
|---|---|---|
| 발견 ID | RA-F01~04, RA3-F001~F041 (45) 보존 + 신규 RA3-F042 | 보존, 중복 없음 |
| 후보 ID | RA3-W01~W20 (20) 보존, 신규 없음 | 보존 |
| 141개 표 | 141행, 완료 93 / 미완료 48, 집계 87·6·2·43·3 | 원표 그대로 |
| UD | UD-01~10 | 보존 |
| V | V01~V64 | 원 V표·§51 보존, 최종은 §66 |
| PM-F | PM-F01~10 | §52 보존, 최종은 §65 |
| 원문 | §1~§53 | 줄을 지우거나 고치지 않음. 안내 4줄과 §54 이후만 추가 |
| HOLD | MS-07 HOLD, #131, AUDIT-05, #383 Open/Review, M10 FAIL, G02~04, EXT-01~27 NOT RUN/DEFERRED | 변경 없음 |
| MS 순서 | MS-07 → 08 → 09 → 10 → 11 → 12 순차, 단일 작업 원칙 | 변경 없음 |
| v0.5 | UNVERIFIED | 유지(다시 찾지 않음) |

ID 숫자 점검(파일 전체): 발견·후보·UD·V·PM-F ID는 줄 단위 검색으로 확인했다. 결과 수치는 채팅 최종 보고에 적는다.

## 68. 남은 제한

- v0.5 기획서: 접근 불가, UNVERIFIED 유지.
- 정적 분석만 했다. 테스트·Unity·빌드·Player를 실행하지 않았으므로 동작 결론은 CONFIRMED-STATIC 수준이다.
- GitHub 상태(Issue·PR·HOLD·마일스톤)는 EXEC-03·04 기록을 재사용했고 다시 조회하지 않았다.
- RA3-F042의 우선순위 P3와 각 보강의 경중은 감사자 판단이다.
- 이번 결론은 RD 문서 기준이다. RD-22가 놓친 이관이 F042 말고 더 있는지는 "RD-n → RD-20 이관 표"를 전수 교차 검증해야 확정된다. 이번에는 13개 문서에서 RD-20으로 가는 이관 문장을 RD-20 본문에서 찾았고, 찾지 못한 것은 F042 하나였다.

## 69. 변경 이력과 최종 판정

### 69.1 변경 이력

| 버전 | 일자 | 내용 |
|---|---|---|
| EXEC-03 | 2026-12-21 | 원 보고서(§1~§36, V01~V64) |
| EXEC-04 | 2026-12-21 | §37~§53 추가, 원문에 "[EXEC-04 보완]" 안내 |
| EXEC-05 | 2026-12-21 | §54~§69 추가. 원문에 "[EXEC-05 보완]" 안내 4줄(§39.8, §51.2 집계, §53.1, §53.3). RD 13개 전문 분석, RA3-F042 신규, 발견 근거 보강 22건, W20 범위 확대, 141 변경분 3행(판정 변경 0), UD 근거 보강 3건, PM-F02·V12 PASS |

ID 관리: 기존 발견 45개, 후보 20개, UD-01~10은 번호를 바꾸지 않았다. 신규 발견은 RA3-F042이고 신규 후보는 없다. 철회·병합된 ID는 없다. 다음 신규 ID는 발견 RA3-F043부터, 후보 RA3-W21부터다.

### 69.2 최종 판정

**PM REVIEW READY — REVISION-AUDIT-01 EXEC-05 FINAL INDEPENDENT AUDIT COMPLETED**

"완료"는 이번 감사 범위(RD 13개 전문 분석과 그 반영)에 한정한다. 제품 구현·설계 개정·GitHub 재편·실제 검증의 완료를 뜻하지 않는다. REVISION-DESIGN-01, 공식 문서·GitHub 재편, MS-07 제품 개발에는 착수하지 않았다. PM 검토를 기다린다.

무결성 값(줄 수·바이트·SHA-256)은 파일 자신 안에 넣으면 값이 바뀌므로 EXEC-05 채팅 최종 보고에 적는다.
