# IP-08 승인과 기준 이력

## 구현 계획 승인 이력 관리 원칙

변경 사유, 사용자 승인, 대상 SHA 또는 원본 해시와 공식 반영 상태를 각각 기록한다.

## SETUP-07A~H 승인 결과

A는 신규 구현 기준, B는 레거시 활용, C는 작업 분해, D는 의존성, E는 Milestone, F는 완료·검증 조건, G는 공식 설계 대조 및 보완, H는 최종 구현 계획 승인이다.

SETUP-07C의 최초 70개 작업은 07D에서 77개로 세분화됐다. 07E·07F는 그 단계의 Milestone과 완료 조건 초안이며, 07G의 공식 설계 대조 및 보완을 거쳐 07H에서 제품 작업 132개와 제품 의존성 288개를 승인했다. 현재 ID·제목·범위는 08B-06 승인 ZIP을 따른다.

SETUP-07A·07B·07E·07F 사용자 제공 원문과, SETUP-07C·07D·07G·07H 및 08A·08B·08P의 PM 인수인계 요약을 구분한다. 공식 RP/RD/TECH/PM은 해당 영역의 근거이고, 08B-03·04는 검증 산출물이며, 08B-06 ZIP은 승인 등록 데이터의 기준이다. 일부 단계의 과거 승인 메시지 전문은 미확보다. 중간 이력의 출처를 표시하되, 공식 문서와 승인 ZIP에서 대조한 최종 기준을 유지한다.

## SETUP-08A 등록 데이터 준비 결과

Milestone별 10개 배치와 별도 DESIGN-UI-01 배치 1개를 작성했다. 승인 원본에는 전수 등록 후보가 포함된다.

## SETUP-08B 검증 및 승인 결과

08B-06 승인 후보에서 133개 등록 레코드, 제품 연결 288개 및 외부 25개를 유지한다.

## 수정 후보 61행 처리 결정

11행 실제 변경, 41행 유지, 6행 승인 재배정으로 대체, RC 3행 보류다.

## 최종 등록 후보 ZIP 식별 정보

ZIP 이름·SHA-256 및 내부 멤버는 [기준 명세](data/baseline-manifest.json)에 기록했다. 논리적 장기 보존 위치는 planning/SETUP-08B-06이다.

## 검증 결과 및 미확인 사항

이전 실행 채팅은 27/27 PASS로 보고했다. 승인 ZIP의 report 및 validation 파일에는 26 PASS, 0 FAIL이 있으며 27번째 검증은 확인되지 않았다. 승인 ZIP을 보존한다.

## SETUP-08P 문서 설계 승인

9개 IP 문서, 11개 구조화 데이터, 정보 관리 책임 및 IP-DOCS-01~07 절차를 승인했다. 이번 작업의 GitHub 관리는 [Issue #128](https://github.com/guswnstjr125/game/issues/128)에 기록한다.

## 공식 기준 버전 확정 기록

IP-DOCS-05에서 develop 대상 PR과 검증 결과를 검토한다. 공식 기준 확정은 이후 사용자 승인, develop 반영 검증, main 통합 검증을 거친다.

## 이후 변경 승인 이력

변경별 근거, 이전 및 승인 후 값, 영향 범위, 검토 결과와 승인 대상 SHA를 기록한다.

**MS-05 IMP-082 추가 (사용자 승인, 2026-12-13).** IMP-039A PM-CHECK-02의 CORE-01~05를 하나의 제품 작업 IMP-082 "Composite Core 실행 기능 구현 — F6~F9 런타임 지원"으로 등록한다. 근거는 IMP-039A [#191](https://github.com/guswnstjr125/game/issues/191)·PR [#322](https://github.com/guswnstjr125/game/pull/322)의 PM-CHECK-02 결과와 사용자 등록 승인이다. 선행은 IMP-039A·IMP-040A·IMP-042이고, IMP-044의 선행에 IMP-082를 추가한다. 기존 연결은 삭제하지 않는다. 변경 전후 값은 제품 132→133, MS-05 18→19, 제품 의존성 288→292, 전체 연결 313→317, 초기 Priority P1 72→73, 초기 Size M 127→128이다. 기준 develop은 `ba4904281ff468c27cc81af375429339e65cf915`다. 08B-06 승인 ZIP은 원래 133개 등록 기준으로 보존하므로 `--approved-zip` 대조는 이 변경 이전 기준이다. 초기 Backlog 예정 133은 최초 등록 기준값이다. GitHub Issue 번호: IMP-082 → [#323](https://github.com/guswnstjr125/game/issues/323) (MS-05, Blocked, P1/M). IMP-044 [#207](https://github.com/guswnstjr125/game/issues/207) 본문의 선행 목록에 IMP-082를 추가했다.

| ID | 기준 |
| --- | --- |
| DATA-01 | 작업 ID 고유성 |
| DATA-02 | 제품과 별도 설계 분리 |
| DATA-03 | Milestone과 작업 배정 검증 |
| DATA-04 | 메타데이터 허용값 검증 |
| DATA-05 | 제품 연결 집합 검증 |
| DATA-06 | 외부 차단 집합 검증 |
| DATA-07 | 순환·누락·중복 검사 |
| DATA-08 | RP 요구사항 보존 |
| DATA-09 | 역사 테스트 및 보충 사례 분리 |
| DATA-10 | RC 미확정 상태 유지 |
| DATA-11 | 중복 책임 및 승인 재배정 확인 |
| DATA-12 | 운영 기준 보존 |
| DATA-13 | 문서 집계와 데이터 대조 |
| DATA-14 | 출처 및 변환 기록 확인 |
| DATA-15 | 미승인 범위 변경 검사 |
| DATA-16 | 완료 작업 ID와 Milestone 보존 |

**MS-05 IMP-084 추가 (사용자 승인, 2026-12-13).** [IMP-084 #326](https://github.com/guswnstjr125/game/issues/326)는 Unity 테스트 어셈블리 컴파일 호환성 복구(P1/S, Backlog)다. 승인 develop `716c9e5b878fefc6f02e9fff28ecdc29094f3c9f`과 IMP-040A에서 13개 파일의 고유 컴파일 진단 133건이 일치했다. 제품 선행 작업은 없으며 전체 카탈로그 및 Unity 연결 검증에 앞서 [IMP-044 #207](https://github.com/guswnstjr125/game/issues/207)의 선행에 IMP-084를 추가했다. IMP-040A의 Unity QA 미완료는 운영상 병합 보류 조건으로 기록한다. IMP-062·064·082 계약과 의존성, 승인 ZIP 및 RP 114개를 보존한다. 제품 133→134, MS-05 19→20, P1 73→74, S 4→5, 제품 연결 292→293, 외부 25 유지, 전체 317→318. SETUP-10·RDY-01~14·PM 적격 판정과 사용자 착수 승인이 필요하다. 복구 구현은 미착수다.

**MS-05 IMP-085·086 추가 및 IMP-084 책임 범위 분리 (사용자 승인 B안, 2026-12-13).** IMP-084의 Unity QA에서 PlayMode는 56건 중 54 PASS·2 FAIL이었고 Windows x64 빌드는 Bee BuildPlayerDataGenerator의 TypeDB 생성 정체와 Unity 자동 직렬화 변경으로 차단됐다. 두 현상의 인과관계는 입증되지 않았다. PlayMode 실패 2건은 IMP-084 이전부터 있던 테스트 계약 불일치다. IMP-085 PlayMode 테스트 계약 복구(P1/S, Backlog)는 기존 AC-05의 PlayMode 완료 조건을 받는다. IMP-086 Unity Windows x64 빌드 환경 안정화(P1/M, Backlog)는 기존 AC-07의 Windows x64 빌드 성공 조건을 받는다. IMP-084는 Unity 컴파일, Core 내부 접근 계약, NUnit·Category 필터 호환성, EditMode·Core 회귀, 필수 CI와 공식 검사로 한정한다. IMP-084 완료는 전체 Unity QA 완료를 의미하지 않는다. 두 작업의 선행은 IMP-084이고 [IMP-044 #207](https://github.com/guswnstjr125/game/issues/207)의 선행에 IMP-085·086을 추가했다. IMP-044의 기존 IMP-084 선행과 다른 차단 조건, IMP-040A의 Unity QA 병합 보류 조건은 유지한다. IMP-067·070은 IMP-044를 거쳐 두 작업에 이어지므로 새 연결을 두지 않는다. Unity 전용 기능 활용 기준은 두 작업의 검증 방법에만 기록한다. 승인 ZIP과 RP 114개를 보존한다. IMP-083은 미등록이며 번호를 재사용하지 않는다. 제품 134→136, MS-05 20→22, P1 74→76, S 5→6, M 128→129, 제품 연결 293→297, 외부 25 유지, 전체 318→322. Issue 등록, SETUP-10·RDY-01~14·PM 적격 판정과 사용자 착수 승인이 필요하다. 두 작업의 구현은 미착수다.

**IMP-085·086 GitHub 등록 (사용자 승인 A안, 2026-12-13).** [IMP-085 #333](https://github.com/guswnstjr125/game/issues/333)(P1/S, type:bug, area:ui·battle)과 [IMP-086 #334](https://github.com/guswnstjr125/game/issues/334)(P1/M, type:bug, area:ui·data)를 MS-05, Projects Backlog로 등록했다. GitHub native dependency는 #333·#334가 [IMP-084 #326](https://github.com/guswnstjr125/game/issues/326)에 차단되고, [IMP-044 #207](https://github.com/guswnstjr125/game/issues/207)이 #333·#334와 누락이던 [IMP-082 #323](https://github.com/guswnstjr125/game/issues/323)에 차단되도록 반영했다. #207의 native 선행 19개는 공식 계획과 일치한다. #326 본문에 책임 범위 분리를 반영했고 상태는 변경하지 않았다. IMP-086에는 Unity Pipeline 1.0.1 도입([#331](https://github.com/guswnstjr125/game/issues/331)·[PR #332](https://github.com/guswnstjr125/game/pull/332))의 실제 Windows Player 배포 제외 검증을 BUILD-ENV-05와 완료 조건으로 추가했다. 기준 develop은 `3472f201e2ced1c3c927782da89d3091ed205e86`이다. 관리 Issue #128·#331은 제품 진척률에서 제외한다. 공식 제품 진척률은 이 관리 PR 병합 전까지 62/134를 유지하고, 병합 후 62/136이 된다. IMP-083은 미등록이며 번호를 재사용하지 않는다. 두 작업의 구현은 미착수다.

**MS-05 IMP-087 추가 및 GitHub 등록 (사용자 A안 승인, 2026-12-15, ENEMY-BOSS-ENC-RUNTIME REGISTER-01).** [IMP-087 #347](https://github.com/guswnstjr125/game/issues/347) 공식 적·보스·인카운터 전투 런타임 연결(P1/L, type:feature, area:enemy·battle·core)을 MS-05, Projects Backlog로 등록했다. CONTRACT-01 분석과 PM 검수 뒤 사용자가 DR-01~11·PM-FIX-01~07을 승인했다. RD-18 §6.12~§6.14의 OWNER-UNRESOLVED 런타임 공백(ENEMY-RT-01~03, BOSS-RT-01~05, BossPatternDef 변환, ENC-RT-A·B, 생성 제한 집행)을 IMP-087 하나에 담당 배정했고 구현은 미착수다(RD-18 §6.15). RD-04 RD04-Q09·I03 공식 명시 편성 예외와 §6.6 카운터 5종, RD-10 D02 성전 압박 예외, RD-16 정예 행동 단계·공식 능력치·B5 광역 대체 세부, RD-18 §6.15를 보완했다. 직접 선행은 IMP-041C·IMP-026B이며, 후보였던 IMP-015·016A·016B·017·041A·041B는 IMP-041C를 거쳐 이미 연결되므로 중복 연결을 두지 않았다. [IMP-044 #207](https://github.com/guswnstjr125/game/issues/207)은 기존 선행 19개를 유지하고 IMP-087을 추가했으며 완료 조건에 IMP-087 인수 계약(DR-11)을 더했다. IMP-043B·IMP-082의 범위·의존성·상태는 바꾸지 않았다. META-05 분할 검토: 공통 실행기·대기열·소환 예산·상태·보스 행동이 같은 전투 상태를 공유하므로 1 Issue / 1 PR 안의 단계별 구현(RT-STEP-01~08)으로 유지한다. 기준 develop은 `d0f3476898c2310d32ebb75925da7ee60af95cc0`이다. 승인 ZIP과 RP 114개를 보존한다. IMP-083은 미등록이며 번호를 재사용하지 않는다. 제품 136→137, MS-05 22→23, P1 76→77, L 2→3, 제품 연결 297→300, 외부 25 유지, 전체 322→325. 공식 제품 진척률은 이 관리 PR 병합 전까지 76/136을 유지하고 병합 후 76/137이 된다. SETUP-10·RDY-01~14·PM 적격 판정과 사용자 착수 승인이 필요하다.

**MS-05 IMP-088~091 추가 및 IMP-044 공식 효과 런타임 선행 배정 (사용자 A안 승인, 2026-12-16, IMP-044 CONTRACT-01·02·PLAN-UPDATE-01).** IMP-044 [#207](https://github.com/guswnstjr125/game/issues/207) CONTRACT-01이 공식 EffectDef 195종 중 156종(C 119 + D 37)의 공식 런타임 미배정을 확인했고(RD-18 §6.2~§6.11의 "후속 런타임, PM 배정"), 사용자는 CONTRACT-02 PM 권장 A안을 승인했다. 신규 제품 작업 4개를 MS-05에 추가한다: IMP-088 공식 카드 효과 실행 기반 및 단일·기본 복합 효과(47종), IMP-089 공식 클래스·공용 스킬 복합 효과 런타임(30종), IMP-090 공식 몬스터 특성 실행 기반 및 전투 트리거(45종), IMP-091 진화·부활·회복 연동 몬스터 특성(34종). 모두 type:feature, P1/L이다. 기존 실행기 재사용 39종과 합쳐 195종의 주 구현 책임을 RD-18 §6.17 추적표에 기록했고, 데이터 연결과 최종 제품 통합 검증은 195종 모두 IMP-044다. 선행: IMP-088 ← IMP-039A~E·IMP-082, IMP-089 ← IMP-088·IMP-039B~E·IMP-040B~D, IMP-090 ← IMP-088·IMP-040A·040B·040E, IMP-091 ← IMP-090·IMP-040C·040D. IMP-044는 기존 선행 20개·범위·완료 조건을 유지하고 선행에 IMP-088~091을 더하며(24개) 완료 조건에 공식 효과 런타임 인수 계약을 추가한다. IMP-044 Size는 M→L로 바꾼다(통합 흐름 9개, IMP-087 L 선례). L 작업의 기존 관례에 맞춰 신규 4건과 IMP-044의 분할 검토(split_review)를 표시한다. D-02: `EFF.NEC.BLOOD_MARK` GrantDeathTrait는 IMP-088에 포함한다. D-04: 공식 모드는 OfficialRequired 통과 시에만, 미지원 효과·초기화 실패 시 fail-closed, 레거시 자동 대체 금지. D-05: RD-18 §5.3에 IMP-037C FIX-10B(PR [#271](https://github.com/guswnstjr125/game/pull/271), 2026-12-07 사용자 최종 승인)의 판정 불가 경고 계약을 문서로 옮겼다(코드·정책 변경 없음). 권장 착수 순서는 IMP-088 → IMP-089 → IMP-090 → IMP-091 → IMP-044다. 기준 develop은 `938685846fe3ab64f6f43e8b010a5f3bf7ed2eca`다. 승인 ZIP과 RP 114개를 보존한다. IMP-083은 미등록이며 번호를 재사용하지 않는다. 제품 137→141, MS-05 23→27, P1 77→81, L 3→8, M 129→128, 제품 연결 300→325, 외부 25 유지, 전체 325→350. 이 기록은 공식 계획 변경 승인이다. 관리 PR 병합, IMP-088~091 GitHub Issue 등록, native 의존성·Milestone·Projects 반영, IMP-044 본문 선행 목록 동기화(현재 본문 19개 → 24개), Ready 전환과 구현은 아직 수행하지 않았으며 각각 별도 승인 대상이다. 공식 제품 진척률은 신규 Issue 등록 전까지 80/137을 유지한다.

**IMP-056A·057B 공식 제품 경로 연결 책임 명확화 (사용자 A안 승인, 2026-12-17, AUDIT-04 RESUME-02 STEP-02·AR-01).** AUDIT-04 RESUME-01은 실제 Unity 제품 경로(`RunMapView`)가 레거시 `SaveFileStore`·`ShopFlow`를 쓰고, 공식 런 저장 v4·공식 프로필 v3·공식 상점 흐름은 Core에만 있음을 확인했다(AR-01). 이 연결 책임 H05는 IMP-047·048·049A 완료 기록([#210](https://github.com/guswnstjr125/game/issues/210)·[#211](https://github.com/guswnstjr125/game/issues/211)·[#212](https://github.com/guswnstjr125/game/issues/212))에서 [IMP-056A #243](https://github.com/guswnstjr125/game/issues/243)·[IMP-057B #246](https://github.com/guswnstjr125/game/issues/246)에 배정됐다. 다만 work-items 범위·완료 조건에는 적혀 있지 않았다. 이번 변경은 두 작업의 `scope`·`completion`·`official_basis`에 이미 승인된 H05 책임을 적는 것이다. 공식 보상·상점 흐름 연결과 보상·상점의 공식 저장 경계 호출은 IMP-056A, 공식 저장·복원·프로필 서비스 연결과 저장 오류·재시도·입력 잠금은 IMP-057B, 실제 전체 플레이·저장·정산 검증은 기존 IMP-068이 맡는다. 새 제품 동작·저장 정책·D 번호는 없고, v3 저장 파일 마이그레이션·복구 정책은 정하지 않는다. IMP 번호·Issue 번호·Priority·Size·Milestone·의존성·Ready 조건과 제품 141개는 그대로다. 기준 develop은 `5edc490065814b15667ee8ec439d30da850dfa2a`다. GitHub Issue 본문 동기화는 이 문서 PR 병합 뒤에 한다. 실제 Unity 연결은 구현하지 않았다.

**MS-07 IMP-050A RC-UI01·RC-UI02 공식 계약 확정 (사용자 A안 승인, 2026-12-19, MS-07 PREP-02·CONTRACT-01).** MS-07 PREP-02 분석과 PM 검수(`PM CONTRACT PROPOSAL ACCEPTED — USER APPROVAL REQUIRED`)에 따라 사용자가 [IMP-050A #233](https://github.com/guswnstjr125/game/issues/233)에 배정된 `RC-UI01`(Core 읽기 모델 단방향 바인딩 및 스냅숏 권위 검증, RD-20 §14 P-01)과 `RC-UI02`(화면 생명주기 구독 해제 및 새 세션 초기화 검증, #233 완료 조건)의 신규 확정 계약안을 승인했다. 두 항목의 역사적 원문 미확보 사실(`original_contract: null`)을 보존하며 역사 원문 복구로 표기하지 않는다. 주 구현 및 직접 검증 책임은 `IMP-050A`(#233), MS-07 단계 통합 검증은 `IMP-059A`(#247), MS-09 최종 Unity 통합 검증은 `IMP-067`(#260)로 확정했다. 나머지 RC 52건은 `UNRESOLVED`를 유지한다. `baseline-manifest.json`에 `approved_rc_contracts` 및 `rc-mapping.json` 해시를 갱신하고 `tools/check_implementation_plan.py`가 승인된 2건의 `CONFIRMED`와 미승인 52건의 `UNRESOLVED`를 엄격 검증하도록 최소 보완했다. 승인 ZIP 원본, RP 114개, 제품 141개, 제품 연결 325개, 외부 차단 25개, 전체 연결 350개, MS-07 0/35 및 공식 진척률 92/141(65.25%)은 불변이다. 기준 develop은 `4f8e93282583ca860849ab936103f1d011778ae3`이다. 실제 `RC-UI01/02` 테스트 실행 결과는 `NOT_RUN`이며, 관리 PR 병합, MS-07/#233 HOLD 해제, `RDY-13` PM 판정, `RDY-14` 사용자 승인 및 `#233` 제품 개발 착수는 모두 미실행 상태로 별도 승인 대상이다.

**MS-07~12 재편 (REVISION-REORG-01, 2026-12-22).** 근거는 [REVISION-DESIGN-01 EXEC-03](https://github.com/guswnstjr125/game/blob/f68bd396dad09aee2f937a2b6a1b263d68c3eb32/docs/audit/DarkLegion_REVISION-DESIGN-01_%EC%83%81%EC%84%B8_%EC%84%A4%EA%B3%84%EC%84%9C.md) §11~§14·§20과 RV-UI-01·RV-IP-01~05·RV-OPS-05, 사용자가 승인한 REVISION-REORG-01 실행 계약서다. 제품 141→158(신규 17), Milestone 9→12, 제품 의존성 325→375, 외부 차단 25→18, 전체 연결 350→393, 최대 동시 구현 2→1이다. 초기 Priority P1 81→98, Size S 6→7·M 128→140·L 8→12다. 완료 93건의 ID·Milestone·기록은 바꾸지 않았고 DATA-16으로 확인한다. 진척률은 93/141(65.96%)에서 93/158(58.86%)로 바뀐다. 분모가 늘어난 이유는 승인 설계의 신규 책임 7건(W03 2건, W04, W08, W10, W12 2건)과 단계별 분할 10건이다. 완료 작업이 줄어든 것이 아니다. 신규 등록: IMP-092 [#388](https://github.com/guswnstjr125/game/issues/388), IMP-093 [#389](https://github.com/guswnstjr125/game/issues/389), IMP-094 [#390](https://github.com/guswnstjr125/game/issues/390), IMP-095 [#391](https://github.com/guswnstjr125/game/issues/391), IMP-096 [#392](https://github.com/guswnstjr125/game/issues/392), IMP-097 [#393](https://github.com/guswnstjr125/game/issues/393), IMP-098 [#394](https://github.com/guswnstjr125/game/issues/394), IMP-099 [#395](https://github.com/guswnstjr125/game/issues/395), IMP-100 [#396](https://github.com/guswnstjr125/game/issues/396), IMP-101 [#397](https://github.com/guswnstjr125/game/issues/397), IMP-102 [#398](https://github.com/guswnstjr125/game/issues/398), IMP-103 [#399](https://github.com/guswnstjr125/game/issues/399), IMP-104 [#400](https://github.com/guswnstjr125/game/issues/400), IMP-105 [#401](https://github.com/guswnstjr125/game/issues/401), IMP-106 [#402](https://github.com/guswnstjr125/game/issues/402), IMP-107 [#403](https://github.com/guswnstjr125/game/issues/403), IMP-108 [#404](https://github.com/guswnstjr125/game/issues/404). 외부 차단에서 풀린 기능 UI 작업의 해제 조건은 RD-20 개정 승인이다. 이 변경은 HOLD 해제나 개발 착수 승인이 아니다. `--approved-zip` 대조는 08B-06 등록 기준으로 남는다.

**REVISION-DOCS-01 공식 문서 개정과 G-3 실행 범위 (사용자 승인, 2026-12-22).** 사용자가 [REVISION-DESIGN-01 EXEC-03](https://github.com/guswnstjr125/game/blob/f68bd396dad09aee2f937a2b6a1b263d68c3eb32/docs/audit/DarkLegion_REVISION-DESIGN-01_%EC%83%81%EC%84%B8_%EC%84%A4%EA%B3%84%EC%84%9C.md) 상세 설계를 최종 승인했고(원본 SHA-256 `d29cc7399bdb3118d4e631838d6875916da418be4f8270b1b52d75dd47dd14c6`), MS-07 PREP-01의 PM 권장안 D-01~06을 승인했다. 이에 따라 §10의 MS-07 착수 전 필수 개정 37건을 RP·RD·TECH·PM·운영 문서에 반영한다. 각 문서의 개정 이력에 이전 문장을 남긴다. RV-OPS-04는 정본 재지정과 함께 적용하기로 한 `O1`(보스 HP·ATK·DEF)·`O2`(테이블별 수량)만 `tools/check_design.py`에 더하고 R1~R17은 그대로 둔다. RV-OPS-06은 카탈로그 필수 모드만 적용한다(아래 RV-OPS-06 문단). G-3는 실행 범위(D-03)만 [IP-06](IP-06-acceptance-gates.md)에 기록한다. 한글 폰트와 라이선스는 IMP-050C(#235) 착수 전 결정 사항으로 남는다(정정 2026-12-23: 선정은 [IMP-079 승인](https://github.com/guswnstjr125/game/issues/147#issuecomment-7509548582)으로 이미 끝나 있었고, 남은 것은 반입과 적용이었다). FIX-QA-07(#383)은 MS-07 착수 차단 조건으로 더하지 않으며 기존 실패·미완료 상태를 유지한다(D-05). 기준 develop은 `6047cd27c3f86be03b3805d3b8c6807b951d61b6`이다. 제품 158개, 완료 93개, 의존성 375, 외부 차단 18, 전체 연결 393은 불변이다. 이 변경은 제품 구현 완료, HOLD 해제, Ready 전환, 개발 착수 승인이 아니다.

**RV-OPS-06 카탈로그 필수 모드 (REVISION-DOCS-01 EXEC-02, 사용자 승인, 2026-12-22).** 사용자가 RV-OPS-06의 카탈로그 필수 모드를 [PR #406](https://github.com/guswnstjr125/game/pull/406) 병합 전 필수 반영 대상으로 확정하고 PM-F01~02 한정 수정을 승인했다. PM-F01: `.github/workflows/checks.yml`의 `check_design` 단계에 `DARKLEGION_REQUIRE_OFFICIAL_CATALOG=required`를 지정한다. PM-F02: `tools/check_design.py`의 R17은 이 모드에서 공식 카탈로그 폴더, JSON, 통합 Excel이 없으면 실패하고 종료 코드 1을 돌려준다. 필수 모드가 아닐 때의 동작은 바꾸지 않는다. 공식·레거시 검사 분리, `O3`·`O4`, R1~R16 역할 변경, `LegacyBotRegression` 제외 해제는 승인된 적용 시점과 선행 조건을 유지한다. 이 변경은 제품 구현, HOLD 해제, Ready 전환이 아니며 기존 QA 상태도 그대로다.

**MS-07 IMP-050B RC-UI03~05 검증 계약 (REVISION-DOCS-01, 사용자 승인 D-04, 2026-12-22).** 승인 설계의 확정 동작과 [IMP-050B #234](https://github.com/guswnstjr125/game/issues/234)의 범위·완료 조건으로 세 항목의 검증 계약을 [RC 계약](data/rc-mapping.json)에 적었다. 번호별 역사 원문은 확보하지 못했다(`original_contract: null`). 등록 자료가 세 번호에 같은 IMP-050B 범위를 배정했으므로 세 항목은 같은 계약 전체를 충족해야 하며, 번호별 구분은 미확정으로 둔다. 주 구현과 직접 검증은 `IMP-050B`(#234), 단계 통합 검증은 `IMP-059A`(#247), 최종 Unity 통합 검증은 `IMP-067`(#260)이다. 나머지 RC 49건은 `UNRESOLVED`를 유지한다. 사용자 승인은 계약 작성과 반영에 대한 것이고 세부 계약의 적합성은 PM 검수에서 판정한다. 제품 구현은 미착수이며 `RC-UI03~05` 실제 테스트는 `NOT_RUN`이다.

**MS-07 IMP-050C 착수와 RC-UI06·07 공통 계약 (사용자 승인 D-1~D-8, 2026-12-23).** 사용자가 [IMP-050C #235](https://github.com/guswnstjr125/game/issues/235)에 한해 MS-07 HOLD 해제, DC-ARC-08 착수 순서와 최대 동시 구현 1의 예외, 폰트·TMP Essentials 반입, 개발 착수를 [승인했다](https://github.com/guswnstjr125/game/issues/235#issuecomment-7971851410). 두 RC는 등록 자료가 같은 IMP-050C 범위를 배정했으므로 [RC 계약](data/rc-mapping.json)에 적은 같은 계약 전체를 충족해야 한다. 번호별 역사 원문은 확보하지 못했고(`original_contract: null`) 번호별 구분은 미확정이다. 주 구현과 직접 검증은 `IMP-050C`(#235), 단계 통합 검증은 `IMP-059A`(#247), 최종 Unity 통합 검증은 `IMP-067`(#260)이다. 나머지 RC 47건은 `UNRESOLVED`를 유지한다. 한글 폰트는 Noto Sans KR 정적 Regular·Bold(2.004, OFL 1.1)이며 원본·OFL 전문·저작권 고지를 `DarkLegion/Assets/_Project/Fonts/NotoSansKR`에 둔다. TMP 화면 전환은 IMP-050B(#234) 병합 뒤에 하고 IMP-050C를 먼저 병합하지 않는다. 두 RC의 전체 완료 판정은 실제 Unity 검증까지 `PENDING`이다. SDF 변환물의 OFL 취급은 출시 전 확인 사항으로 남는다.

**MS-07 IMP-092 착수와 문구 표 계약 (사용자 승인 D01~D05, 2026-12-23).** 사용자가 [IMP-092 #388](https://github.com/guswnstjr125/game/issues/388)에 한해 MS-07 HOLD 해제, Size M→L, 검증 T10·T11 추가, 문구 표 분리 배치와 데이터 기반 인자 공급을 [승인했다](https://github.com/guswnstjr125/game/issues/388#issuecomment-7978416353). Size 합계는 M 140→139, L 12→13이다. 같은 날 창작·용어 문구 78개도 [승인했다](https://github.com/guswnstjr125/game/issues/388#issuecomment-7979459838). 공식 규칙에 맞추는 정확성 보완은 재승인 없이 반영한다. EXEC-01 검수 뒤 최소 보완과 #388에만 적용하는 검증 예외·이관도 [승인했다](https://github.com/guswnstjr125/game/issues/388#issuecomment-7980809696). 다른 MS-07 항목의 HOLD는 그대로다. 병합과 Issue 종료는 승인 범위에 없다.

**MS-07 자율 개발 묶음의 승인 D1~D4 (MS-07 AUTONOMOUS EXEC-01 RESUME-01, 사용자 승인, 2026-12-23).** 사용자가 MS-07 잔여 16개 Issue(#236~#247, #249, #389~#391)를 한 묶음으로 개발하도록 승인했다. D1(G-1): 제품명과 회사명은 모두 `DarkLegion`이다. 새 저장 폴더는 `%USERPROFILE%\AppData\LocalLow\DarkLegion\DarkLegion`이고 기존 `LocalLow\DefaultCompany\DarkLegion`과 함께 보호한다. 기존 저장 파일을 자동으로 옮기거나 지우거나 바꾸지 않는다. D2: 이 16개에 한해 선행 Issue의 병합·Done 대신 구현 완료, 필수 검증 통과, 통합 브랜치 반영, Draft PR과 증거 확보로 후속 착수를 허용한다. 의존성 자체는 바꾸지 않으며 다른 Milestone에 적용하지 않는다. D3: `RC-UI08~29`와 `RC-UI32`를 승인 설계에 근거해 [RC 계약](data/rc-mapping.json)에 작성·적용한다. 계약 작성은 검증 PASS가 아니며 `RC-UI06·07`은 `PENDING`을 유지한다. D4: #391의 실제 제거는 승인하지 않았고 준비 자료만 만든다. 병합, Issue 종료, Done 전환, MS-08 이후 착수는 승인 범위에 없다.

**MS-07 IMP-057B RC-UI27·28 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 두 번호에 같은 [IMP-057B #246](https://github.com/guswnstjr125/game/issues/246) 범위를 배정했으므로 같은 계약 전체를 충족해야 한다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-051 RC-UI08·09 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 두 번호에 같은 [IMP-051 #236](https://github.com/guswnstjr125/game/issues/236) 범위를 배정했으므로 같은 계약 전체를 충족해야 한다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-055 RC-UI21 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-055 #242](https://github.com/guswnstjr125/game/issues/242)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-056A RC-UI22·23 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-056A #243](https://github.com/guswnstjr125/game/issues/243)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-056B RC-UI24·25 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-056B #244](https://github.com/guswnstjr125/game/issues/244)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-057A RC-UI26 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-057A #245](https://github.com/guswnstjr125/game/issues/245)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-052A RC-UI10·RC-UI11 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-052A #237](https://github.com/guswnstjr125/game/issues/237)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-052B RC-UI12·RC-UI13 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-052B #238](https://github.com/guswnstjr125/game/issues/238)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-053 RC-UI14~RC-UI16 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-053 #239](https://github.com/guswnstjr125/game/issues/239)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-054A RC-UI17·RC-UI18 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-054A #240](https://github.com/guswnstjr125/game/issues/240)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-054B RC-UI19·RC-UI20 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-054B #241](https://github.com/guswnstjr125/game/issues/241)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-080 RC-UI32 검증 계약 (RESUME-01 D3, 2026-12-23).** 등록 자료가 [IMP-080 #249](https://github.com/guswnstjr125/game/issues/249)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 범위는 MS-07분인 전투 기록이다. 단계 통합은 `IMP-059A`(#247), 최종 Unity 통합은 `IMP-067`(#260)이다.

**MS-07 IMP-059A RC-UI29 검증 계약과 FIX-01 보완 (RESUME-01 D3, FIX-01 사용자 승인, 2026-12-24).** 등록 자료가 [IMP-059A #247](https://github.com/guswnstjr125/game/issues/247)에 배정한 번호다. 번호별 역사 원문은 없다(`original_contract: null`). 범위는 #247 재편 계약 그대로이고 완료 조건을 줄이지 않았다. IMP-059A는 HOLD이며 착수하지 않았다. 실행 결과는 NOT RUN이고, #391 제거와 스모크 재통과 전에는 실행할 수 없다(BLOCKED). 이미 승인된 D-107·D-108과 RD-20 RV-20-06을 `RC-UI12·13`, `RC-UI17·18`, `RC-UI32`의 기대 동작에 연결했다. `RC-UI06·07`은 `PENDING`을 유지한다.

**MS-07 기존 실패 시험의 한시적 예외 (FIX-02, 사용자 승인, 2026-12-24).** 사용자가 [#390에서 승인했다](https://github.com/guswnstjr125/game/issues/390#issuecomment-8007738809). 원문: «기존 실패 시험은 정확한 시험명과 기존 실패 근거를 고정하고 공식 제품 경로에 영향이 없는 경우에만 #391 제거 전까지 한시적 예외를 승인한다. 간헐 실패는 별도 관리하며 신규 실패 허용 및 예외 자동 연장은 금지한다.» 시험 결과는 FAIL로 두고 PASS로 바꾸지 않는다. 적용 범위는 #390 제거 전 스모크와 #391 착수 적격성 평가뿐이다. #391 대상별 검증, 제거 뒤 #390 재검증, #247, MS-07 완료, MS-08에는 이어지지 않는다. 시험별 적격 판정의 확정은 PM 검토(PENDING)다. #391 제거는 승인하지 않았다.

**BALANCE-REVISION-01 공식 밸런스 설계 개정 (사용자 승인 `UD-01 A`·`UD-02 A`·`UD-03 B`·`UD-04 A`·`UD-05 A`, 2026-12-24, 기준 `feature/ms07-issue-390` HEAD `bdd9c084801ab963baef317130572d6a1244f48a`).** BALANCE-REBALANCE-01 EXEC-03 결과를 바탕으로 E3 공식 밸런스 설계 개정(`UD-01 A` 적 20종·3~5층 보스 편성 3개·고유 카드 10종, `UD-02 A` 시작 유물 4종, `UD-03 B` `DEC-06` 개정, `UD-04 A` `TOP-C2-Impl-1`, `UD-05 A` `#423` 위 단일 밸런스 작업 단위 방향 및 PM 의존성 보완)을 공식 설계 문서에 반영한다. 공식 구현 계획 데이터(`docs/implementation/data/*`)와 제품 158개, 제품 의존성 375개, 외부 차단 18개, 전체 연결 393개는 변경하지 않는다. 완료 93개는 재편 당시(REVISION-REORG-01, 2026-12-22)의 기준값이며 `baseline-manifest.json`에 그대로 둔다. 그 뒤 [IMP-050B #234](https://github.com/guswnstjr125/game/issues/234)·[IMP-050C #235](https://github.com/guswnstjr125/game/issues/235)·[IMP-092 #388](https://github.com/guswnstjr125/game/issues/388)이 2026-12-23에 완료되어, 2026-12-25 GitHub 기준 완료된 제품 Issue는 96개다. 이번 승인은 공식 설계 문서 개정에 한정되며, 제품 코드·Excel·JSON·테스트 수정, GitHub 쓰기, 신규 Issue/PR 등록, `#410~423` 병합, `#391` 제거 착수, `#247` HOLD 해제, `#257`·`#394`·MS-08 착수는 승인하지 않았다. 공식 승률(`NOT MEASURED`), 실제 사용자 플레이(`NOT RUN`), 재미 검증(`NOT RUN`) 및 기존 모든 HOLD를 그대로 유지한다. EXEC-02 독립 검증(2026-12-25)에서 승인일과 완료 건수의 기준 시점을 적었다.

**BALANCE-REVISION-01 FINALIZE-01 최종 사용자 승인 (2026-12-25, 기준 `feature/ms07-issue-390` HEAD `bdd9c084801ab963baef317130572d6a1244f48a`).** 사용자가 `PD-REV-01 A`(시작 유물 정식 ID·데이터 구조), `PD-REV-02` (가) A·(나) B(구원의 성서 경계), `PD-REV-03 A`(망자의 왕관 토큰 사망 포함), `PD-REV-04 A`(TOP 문구 3개 분리), `PD-REV-05`(구현 단위), `PD-REV-06`(2단계 표본의 MS-08 이관), `PD-REV-07 A`(공식 카탈로그 JSON LF 고정), `PD-REV-08`(기존 HOLD 유지)을 승인했다. 규칙과 데이터 결정은 `01` §7의 D-112~D-119에 적었다. 구현 단위(`PD-REV-05`)의 내용은 새 제품 Issue 1개와 PR 1개, [PR #423](https://github.com/guswnstjr125/game/pull/423) 위 구현, `POOL.TOP.*`로 TOP 판정, 공식 검사기 수정 포함, 결정 이력 등록 포함이다. [IMP-094 #390](https://github.com/guswnstjr125/game/issues/390)에 넣거나 여러 제품 Issue로 나누지 않는다. XL은 원칙적으로 나눈다는 P114와 달리 한 Issue로 두는 것도 이 승인에 따른다. 이 승인은 방향 승인이며 구현 착수 승인이 아니다. Issue 등록, PR 생성, 병합, 구현 계획 데이터 변경은 하지 않았고, 제품 158개·제품 의존성 375개·외부 차단 18개·전체 연결 393개는 그대로다. 이 승인으로 해제한 HOLD는 없다.

**BALANCE-IMPLEMENTATION-01 IMP-109 신규 Issue 등록 및 구현 착수 승인 (사용자 최종 승인, 2026-12-25, 기준 PR #423 HEAD `bdd9c084801ab963baef317130572d6a1244f48a`).** ChatGPT PM 최종 설계 검수(`PM FINAL DESIGN REVIEW PASS WITH EXPLICIT LIMITATIONS`) 후 사용자가 BALANCE-REVISION-01 최종 설계 반영, [IMP-109 #424](https://github.com/guswnstjr125/game/issues/424) 신규 제품 Issue 실제 등록, Projects 등록(`P1`/`XL`) 및 BALANCE-IMPLEMENTATION-01 단일 Issue·단일 Draft PR 구현 착수를 [승인했다](https://github.com/guswnstjr125/game/issues/424#issuecomment-8050782652). 운영 예외 2건을 적용한다: (1) `RDY-02` 예외 — 선행 PR `#410~#423` 미병합 상태에서 직접 선행 6개(`#240, #241, #243, #244, #245, #249`)의 `bdd9c084` 통합 반영을 확인하고 `#423` 위 연쇄 착수 허용(선행 Issue를 Done으로 간주하지 않음), (2) `P114` 예외 — Size `XL`을 분할하지 않고 단일 Issue·단일 PR로 유지. 계획 데이터 10개 파일을 신규 구현 PR의 첫 커밋에서 갱신하여 제품 Issue 158→159, 전체 작업 159→160, MS-07 20→21, P1 98→99, XL 0→1, 제품 의존성 375→382(선행 6, 후속 `#247` 1), 전체 연결 393→400으로 반영한다(`develop` 별도 관리 PR 미생성, 재편 당시 완료 기준값 93 및 2026-12-25 GitHub 완료 96건 보존; 제품 전체 진행률 96/159 = 60.38%, MS-07 4/21 = 19.05%). 구현 브랜치와 `develop` 계획 데이터 사이의 일시적 차이는 본 PR 병합 시 해소된다. 이 승인으로 해제된 기존 HOLD는 0건이며 병합·Issue 종료·#390 완료·#391 제거·#247 통합·MS-08 착수는 미승인이다.

**BALANCE-IMPLEMENTATION-01 FIX-02 승인 (사용자 승인, 2026-12-25).** 사용자가 [IMP-109 #424](https://github.com/guswnstjr125/game/issues/424)의 PM-F03~F06 수정, PM-V02 근거 보완, PM-V03 시험 취약점 검증과 D10 A안을 [승인했다](https://github.com/guswnstjr125/game/issues/424#issuecomment-8067019812). D10 A안은 IMP-109가 더한 화면 문구를 공식 문구 표로 옮기는 결정이며 `01` §7의 D-120이다. 공식 문구 키는 668개에서 679개가 됐다. 공식 테이블 16종 672행, E3 수치, 저장 형식, DLCF1은 바꾸지 않는다. D06~D08과 PM-H03을 비롯한 기존 HOLD는 그대로이며 병합은 승인되지 않았다.

**REVISION-MS08-DOCS-01 MS-08 실행 계획·밸런스·QA·RC-UI30·31·재미 평가 공식 문서 및 계획 데이터 개정 (사용자 A안 승인, 2026-12-28, 기준 `develop` HEAD `cfdb9e0c926acca8279b1f30dea470098fc0651c`, Tree `b6d416274e557e92e003ed4890509efa6d20ae71`).** ChatGPT PM이 작성한 `REVISION-MS08-DESIGN-01` 최종 상세 설계와 `RC-UI30·31` 공통 대체 계약에 대한 사용자 최종 승인에 따라 공식 문서(`RP-06`, `RD-20`, `RD-21`, `RD-22`, `IP-00·02·03·04·05·06·08`), 구조화 계획 데이터(`docs/implementation/data/*`), 계획 검증 도구(`tools/check_implementation_plan.py`)를 갱신한다.
- **MS-08 작업 재편 (15→7 대표 + 8 흡수)**: 대표 7개(실행 순서: `#250 IMP-060` 공식 시뮬레이터 → `#251 IMP-061A` 3종 독립 봇 정책 → `#255 IMP-063` 통계 및 DL-HBE → `#395 IMP-099` 선행 통합 기능 QA → `#254 IMP-062` 전체 런 자동화 및 통합 검증 → `#392 IMP-096` 맵 구성 성립 검사 → `#256 IMP-064` 기초 밸런스·실플레이·최종 중간 QA[내부 순서: Windows Player 중간 빌드·스모크 선행 후 실플레이]). 흡수 8개(`#252 IMP-061B→#251`, `#253 IMP-061C→#251`, `#257 IMP-081→#255`, `#248 IMP-059B→#395`, `#393 IMP-097→#395`, `#394 IMP-098→#254`, `#396 IMP-100→#256`, `#397 IMP-101→#256`)는 기존 ID·Issue·책임·HOLD·이력을 보존하고 `status: "absorbed"`로 표시하며 제품 개발 완료로 집계하지 않는다.
- **계획 수량 및 의존성 전후**: 역사적 제품 기록 `159` 유지, 유효 제품 `159→151`, 흡수 `0→8`, 기존 완료 `113`(MS-01~07 전체, `DATA-16` 보존), 유효 미완료 `46→38`, MS-08 유효 `15→7`, 신규 제품 Issue `0`, 신규 Milestone `0`. 제품 의존성은 기존 `382`(구 `external-dependencies.json` 미갱신 표기 `375` + IMP-109 추가 `7`)에서 흡수 축약으로 정확히 **`366`**개(`-16`), 외부 의존성 **`18`**개 보존, 전체 연결 **`384`**개(순환·자기 참조·중복·누락 참조 각 `0`). 재편 후 계산상 완료율은 `113/151(74.83%)`이나 계획 분모 변경에 따른 수치이며, 실제 GitHub Issue·Projects 재편 실행 및 PM 무결성 검증 전까지 공식 운영 진행률은 **`113/159(71.07%)`**를 유지한다.
- **B-01~14 3단계 분리 및 B-14 이중 승인**: 기존 ID·목적·공식·기준을 보존하고 MS-08 기초 밸런스(`B-14 1단계` MS-08 종료용 기초 밸런스 승인 → MS-09 진입 필수), MS-09 분기 경로별 밸런스(기존 전체 밸런스 재평가 제외 문구 개정, `FV-08·09`·`M9-01~09` 유지), MS-12 최종 밸런스 QA 및 재미 평가(`B-14 2단계` MS-12 종료용 최종 밸런스 승인 → 출시 필수)로 분리한다.
- **실제 플레이·FV-01~24·재미 평가·RC-UI30·31**: MS-08 실제 플레이는 4클래스 각 전체 런 1회(총 4회, 강제 승리 조작 금지) + 미발생 필수 기능 집중 시나리오로 개정하고 검증 유형 7구분을 엄격 분리(AI GUI 플레이의 사람 플레이 대체 금지)한다. `FV-03·04·06·07·15·17·23` 표본 계약을 개정(신규 사용자 4명 중 3명 1층 보스 잠정 기준은 MS-12 사람 관찰로 승계, MS-12 8런 계약 유지)하고 `FV-01~24` 원문 계약을 보존한다. `RC-UI30·31`은 역사 원문 미확보(`original_contract: null`) 사실을 보존하며 사용자 승인 공통 대체 계약(`#395 IMP-099`, 최종 `#260 IMP-067`, 단일 공통 실행, `CONFIRMED` 30→32, `UNRESOLVED` 24→22)으로 등록한다(`RC-UI29` 및 `#247` 예외 불변). MS-12 재미 평가 계약(12개 평가 대상·최종 후보 시점·평가 주체·7구분 보고·임의 합격 점수 금지·출시 전 사용자 판단 기록)을 추가한다.
- **보호 및 미승인 경계**: `#248`·`#393`·`#395` 기존 HOLD 및 모든 단계별 승인 게이트를 유지·승계(`#395`에 전부 승계)한다. MS-07 공식 종료 미승인(T09 원시 FAIL 3건, RC-UI29 최종 후보 미재실행, 설정 변경 가능 5종 + 16:9 고정 안내 증거 부족, 사용자 임시 그래픽 확인, `#383` M10·G02~04, 외부 PC·UIA, ComputeBuffer F035 제한 보존), MS-08 개발 미착수, 저장 계약(Run v4·Profile v3·`DLCF1`), 공식 데이터(16종 672행·카드 192·유물 16·문구 679키), 레거시 자산(JSON 32·SO 426)을 전혀 변경하지 않는다. 이번 승인은 문서·계획 데이터 개정과 Draft PR 제출에 한정되며 PR 병합, 실제 GitHub Issue·Projects 재편, MS-07 종료, HOLD 해제, MS-08 제품 개발 착수는 미승인이다.

**IMP-099 EXEC-04·EXEC-05 공식 문구 737키 승인과 문서 정합 (사용자 승인, 2027-01-01).** 사용자가 [IMP-099 #395](https://github.com/guswnstjr125/game/issues/395) EXEC-04에서 화면 코드에 박혀 있던 문구를 공식 문구 표로 옮기는 것을 승인했고, EXEC-05에서 그 수를 현재 기준 문서에 맞추는 제한된 변경을 승인했다(PM A안). 구현과 근거는 [PR #440](https://github.com/guswnstjr125/game/pull/440)과 [EXEC-04 결과 댓글](https://github.com/guswnstjr125/game/issues/395#issuecomment-8271931109)에 있다.
- **수량**: 기존 679키 + EXEC-04 승인 58키(`ui.limit` 36, `ui.stat` 7, `ui.intent` 5, `ui.status` 5, `ui.zone` 3, `ui.floor` 2) = **현재 737키**. 기존 679키의 키와 값은 하나도 바꾸지 않았다.
- **바뀌지 않는 것**: 공식 테이블 16종 672행과 콘텐츠 지문 `DLCF1`(문구는 지문에 들어가지 않는다), Run v4·Profile v3.
- **고친 기준 문서**: `RD-18` §18 5번, `IP-06`의 보호 계약. `01` D-120, 이 문서의 이전 승인 이력, `RD-22` 개정 이력에 남은 679는 당시 기록이므로 고치지 않는다. 새 D 번호는 만들지 않는다.
- **승인하지 않은 것**: PR 병합, Issue 종료, HOLD 해제, 실제 4K 예외, 737키의 추가 변경.

**REVISION-MS08-HUMAN-PLAY-01 사람 직접 플레이 4런의 MS-12 이관 (사용자 승인, 2027-01-02, https://github.com/guswnstjr125/game/issues/256#issuecomment-8296308041).** 사용자가 이미지 적용 뒤에 직접 플레이하기로 정해, MS-08의 사람 직접 플레이 계약을 MS-12로 옮긴다. `REVISION-MS08-DOCS-01`의 기록은 고치지 않으며, 아래 항목은 이 개정이 우선한다.
- **옮기는 것**: 사용자 직접 전체 런 4회(NEC·ELE·BEA·HOL 각 1회), 상세 설계 §6.4.3 ④(숙련자 실플레이로 5층 보스 처치 1회 이상), `FV-03·06·17`과 `B-10`의 사람 몫(체감 난이도·전략·전투/런 시간). 받는 곳은 [IMP-068 #261](https://github.com/guswnstjr125/game/issues/261)이다.
- **MS-08에 남는 것**: 자동화 측정과 봇 조건 §6.4.3 ①~③, 순수 마법 20조합, 필수 기능 집중 시나리오, `FV-24`, `B-14` 1단계. 사람 플레이가 없다는 사실은 1단계 승인 자료에 "사람 조건 대기(MS-12)"로 적는다.
- **MS-12에 원래 있던 것은 그대로**: 대표 전략 최소 8런, 신규 사용자 관찰, 재미 평가, `B-14` 2단계.
- **증거 공유**: 한 런을 8런과 4런에 함께 세는 조건은 `IP-05`의 네 가지다. 함께 세도 최소 8런은 줄지 않는다.
- **판정 기준**: §6.4.3의 기준값, 30~45%, 표본 수는 바꾸지 않는다. 확인 시점만 나눈다. ④가 확인되기 전에는 어느 전략도 최종 "성립"으로 적지 않고 "봇 조건 충족(사람 조건 대기)"으로 적는다.
- **상세 설계 `f68bd396`**: 고정 문서라 고치지 않는다. §6.4.3 ④, §14.2, `FV-03·04·06·07·17`, `PV-02`의 "MS-08 실플레이" 시점은 이 개정이 우선한다.
- **바뀌지 않는 것**: 제품 의존성 366 + 외부 18, 작업 수, 제품 코드·공식 데이터·저장 형식, AI GUI 플레이로 사람 플레이를 대신하지 않는 규칙, 모든 HOLD. MS-09 `IMP-104`(#400)의 분기 맵 기능·실제 Player 진행·경로 선택·저장·복원·노드 연결·진행 차단·회귀 검증은 MS-09에 유지하고, 사용자 직접 체감 난이도·재미·선택 의미의 인간 주관 평가는 MS-12 `#261`로 이관한다. 자동화 또는 AI GUI를 인간 체감 평가로 표시하지 않는다.
