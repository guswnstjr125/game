# IP-06 승인 게이트

## 기존 PM 정책과의 관계

공식 PM 정책 214개를 유지한다. 구현 운영 기준 59개와 문서·데이터·원본 기준 57개는 해당 운영 절차에 적용한다.

## Backlog 등록 기준 BL-01~12

| ID | 기준 |
| --- | --- |
| BL-01 | 고유 Issue ID 및 제목 확정 |
| BL-02 | 목적과 포함·제외 범위 확정 |
| BL-03 | 공식 RP/RD 및 PM 정책 근거 명시 |
| BL-04 | Type·Area·Priority·Size 확정 |
| BL-05 | Milestone 배정 확정, DESIGN-UI-01 예외 |
| BL-06 | 선행 의존성·외부 차단 조건 확정 |
| BL-07 | 기본 완료 조건 및 테스트 유형 명시 |
| BL-08 | 미확정 테스트·RC 계약 명시 |
| BL-09 | 기존 Issue·PR 관계 기록 |
| BL-10 | 공식 구현 계획 승인 및 문서 반영 |
| BL-11 | 등록 데이터 최종 검증 통과 |
| BL-12 | 사용자 등록 실행 승인 |

## Ready 전환 기준 RDY-01~14

| ID | 기준 |
| --- | --- |
| RDY-01 | 공식 구현 계획과 Issue 범위 일치 |
| RDY-02 | 모든 필수 선행 Issue Done |
| RDY-03 | 외부 설계 차단 해소 |
| RDY-04 | 관련 RP/RD 요구사항 확인 |
| RDY-05 | 관련 역사 테스트 담당 및 적용 여부 확정 |
| RDY-06 | 관련 RC 검증 계약 확정 및 승인 |
| RDY-07 | 필수 테스트 및 회귀 검증 범위 확정 |
| RDY-08 | 완료 조건과 수동 QA 범위 확정 |
| RDY-09 | 레거시 코드 재사용·수정 범위 확인 |
| RDY-10 | Priority·Size 및 분할 필요성 확인 |
| RDY-11 | 개발 환경 및 검증 가능 여부 확인 |
| RDY-12 | 동시 작업 충돌 여부 확인 |
| RDY-13 | PM Ready 적격 판정 |
| RDY-14 | 사용자 Ready 전환 승인 |

**G-3 실행 범위 (REVISION-DOCS-01, 2026-12-22, 사용자 승인 D-03)**

RDY-11(개발 환경 및 검증 가능 여부)은 아래 실행 범위로 판단한다.

| 구분 | 승인 실행 범위 |
| --- | --- |
| 공식 문서 개정 | Claude Code Cloud |
| 제품 코드 구현 | Claude Code Cloud |
| Core 검증 | GitHub Actions 필수 CI 및 해당 작업 계약 |
| Design 검증 | GitHub Actions 필수 CI 및 해당 작업 계약 |
| Unity 버전 | 6000.3.29f1 |
| Unity EditMode | Windows 로컬 개발 환경 |
| Unity PlayMode | Windows 로컬 개발 환경 |
| Unity GUI | Windows 로컬 개발 환경 |
| Windows Player 빌드 | 해당 작업의 필수 계약에 따라 Windows 환경 |
| 실제 실플레이 | 해당 작업의 필수 계약에 따라 Windows 환경 |
| 최종 검수 | ChatGPT PM |
| 최종 승인 | 사용자 |

Cloud 구현과 Windows 검증을 나누는 작업은 다음 조건을 지킨다.

- 동일 작업 및 동일 승인 범위로 진행한다.
- 검증 대상 Commit·Tree를 식별한다.
- 실제 Unity 검증 결과를 확보한다. GUI 검증이 필수이면 실제 GUI 증거를 확보한다.
- 검증 이후 변경이 생기면 영향 범위를 다시 확인한다.
- 필수 검증이 끝나지 않은 상태에서 완료 또는 병합 적격으로 판정하지 않는다. 필수 Unity 검증을 생략하거나 Core·Design CI로 대체하지 않는다.
- 동일 작업을 여러 AI에게 중복 구현하도록 하는 운영 방식은 허용하지 않는다.
- Windows 검증 담당 AI는 해당 시점에 선정한다.

G-3의 나머지 조건인 한글 폰트와 라이선스는 Noto Sans KR 정적 Regular·Bold(2.004, OFL 1.1)로 정했다([선정 승인](https://github.com/guswnstjr125/game/issues/147#issuecomment-7509548582), [반입 승인](https://github.com/guswnstjr125/game/issues/235#issuecomment-7971851410)). 선정이 적용 완료를 뜻하지는 않는다. TMP 적용과 실제 Unity 검증은 IMP-050C(#235)에서 하며 위 검증 의무는 그대로다.

## 메타데이터 관리 META-01~09

| ID | 기준 |
| --- | --- |
| META-01 | 현재 133개 Priority 일괄 승인 |
| META-02 | 현재 133개 Size 일괄 승인 |
| META-03 | Ready 전 실제 작업 범위 재확인 |
| META-04 | Priority보다 선행 의존성 우선 |
| META-05 | L 작업 시작 전 분할 필요성 검토 |
| META-06 | XL 발생 시 작업 분할 검토 및 공식 P114 원칙 적용 |
| META-07 | AI 사용량에 따른 Size 변경 금지 |
| META-08 | 값 변경 시 사유 기록 및 사용자 승인 |
| META-09 | Size를 진척률 가중치로 사용하지 않음 |

## 중복 테스트 책임 DUP-01~07

| ID | 기준 |
| --- | --- |
| DUP-01 | 동일 테스트 ID의 복수 Issue 참조 허용 |
| DUP-02 | 데이터 검증·구현·공통 계약·통합·회귀 책임 구분 |
| DUP-03 | 동일 목적의 테스트 코드 중복 작성 방지 |
| DUP-04 | 선행 Issue에 후속 기능 구현을 강제하지 않음 |
| DUP-05 | 구체적인 필수 테스트 범위는 Ready 전 확정 |
| DUP-06 | 참조 존재와 실제 테스트 성공을 구분 |
| DUP-07 | 통합 및 회귀 검증 책임 보존 |

## 역사 테스트 관리 HIST-01~08

| ID | 기준 |
| --- | --- |
| HIST-01 | 역사 테스트 501개 기준 보존 |
| HIST-02 | VERIFIED 7개 매핑 기록 유지 |
| HIST-03 | CANDIDATE 440개는 관련 Issue Ready 전 검토 |
| HIST-04 | UNRESOLVED 54개 원문 미확보 상태 보존 |
| HIST-05 | 미연결 원문 188개 담당 추적 |
| HIST-06 | RD-04 보충 35개 별도 관리 |
| HIST-07 | 과거 테스트 성공으로 신규 구현 성공을 대체하지 않음 |
| HIST-08 | 기존 449개 매핑 목록 정확한 동일성 미확인 명시 |

## RC 계약 관리 RC-01~09

| ID | 기준 |
| --- | --- |
| RC-01 | 역사 테스트와 별도 관리 |
| RC-02 | 현재 공식 RP/RD 기준으로 재정의 |
| RC-03 | 기존 번호별 계약 복원으로 표기하지 않음 |
| RC-04 | 개별 계약에 사용자 승인 필요 |
| RC-05 | RC-SAVE-16 표기 문제를 계약 확정 시 해결 |
| RC-06 | RC-PLAN01~04 담당 배정을 계약 확정 시 해결 |
| RC-07 | UI 설계 변경 승인 후 영향 범위 재검토 |
| RC-08 | 관련 Issue Ready 전 필수 계약 확정 |
| RC-09 | 역사 테스트 501개에 합산하지 않음 |

## 완료 승인 기준 AC-01~12

| ID | 기준 |
| --- | --- |
| AC-01 | 승인된 RP/RD 요구사항 충족 |
| AC-02 | Issue에 명시된 구현 범위 충족 |
| AC-03 | 범위 외 변경 및 임의 설계 변경 없음 |
| AC-04 | 필수 단위 테스트 통과 |
| AC-05 | 관련 회귀 및 통합 테스트 통과 |
| AC-06 | 필수 CI 성공 |
| AC-07 | 완료 차단 결함 및 미검증 필수 항목 없음 |
| AC-08 | 개발 담당 결과 보고 완료 |
| AC-09 | ChatGPT PM 독립 검토 PASS |
| AC-10 | 사용자 최종 승인 |
| AC-11 | 승인된 PR 병합 및 반영 결과 검증 |
| AC-12 | Issue 종료 및 Projects Done 반영 |

읽기 전용 작업에서 PR 관련 조건을 적용하지 않는 경우 그 사유를 기록한다.

## PM 검증 판정 기준

PASS, CONDITIONAL PASS, PARTIAL PASS, FAIL, BLOCKED로 기록한다. 필수 검증과 증거를 충족한 PASS만 일반 완료 및 병합 승인 대상으로 제안한다.

## 등록 준비와 개발 준비 상태 분리

승인 후보 데이터 검증 상태는 true다. registration_ready=false, implementation_ready=false, ready_issue_count=0, product_implementation_started=false를 유지한다.

## 예외 처리 및 사용자 승인

정본 간 충돌·누락·필수 검증 실패 시 대상 작업을 차단하고 증거, 영향, 필요한 결정을 보고한다.
