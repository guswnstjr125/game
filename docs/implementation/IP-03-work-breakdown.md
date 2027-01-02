# IP-03 제품 작업 분해

## 작업 분해 기준

실행, 데이터, 검증의 역할과 승인된 완료 범위를 기준으로 나눈다. 작업 목록은 [work-items.json](data/work-items.json)을 참조한다.

## IMP ID 및 작업 식별 규칙

IMP ID는 승인 계획의 고유 키다. 실제 생성 후 별도 등록 대응표에 GitHub Issue 번호를 연결한다.

## 작업 유형·영역·Priority·Size 기준

[PM-04](../pm/PM-04-issue-management.md)의 허용값을 적용한다. 다음 표는 초기 승인값이다. 실시간 값은 Projects에서 관리한다.

## MS-01 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-001 | [IMP-001] Core 아키텍처 및 기존 구조 검증 | refactor | core | P1 | S |
| IMP-002 | [IMP-002] 결정적 RNG 기반 | feature | core/sim | P1 | S |
| IMP-003 | [IMP-003] Action Queue 실행 기반 | feature | core/battle | P1 | M |
| IMP-004 | [IMP-004] TriggerBus 및 Flush | feature | core/battle | P1 | M |
| IMP-005 | [IMP-005] 실행 예산 및 깊이 제한 | feature | core/battle | P1 | M |
| IMP-006 | [IMP-006] 비상 중단 및 오류 계약 | feature | core/battle/save | P1 | M |
| IMP-007 | [IMP-007] 런타임 데이터 및 ID 수명 | feature | core/data | P1 | M |
| IMP-008 | [IMP-008] Core 기반 통합 검증 | test | core | P1 | M |
| IMP-036 | [IMP-036] 데이터 스키마 및 공통 검증 | feature | data/core | P1 | M |
| IMP-037A | [IMP-037A] Excel→JSON 내보내기 | feature | data | P1 | M |
| IMP-037B | [IMP-037B] Core JSON 로더 | feature | data/core | P1 | M |
| IMP-037C | [IMP-037C] 데이터 검증 및 Unity 빌드 연결 | feature | data/ui | P1 | M |
| IMP-046 | [IMP-046] 저장 파일 원본 보호 | feature | save/core | P1 | M |
| IMP-071 | [IMP-071] JU 및 이벤트 계약 | feature | core/battle | P1 | M |
| IMP-072 | [IMP-072] 공통 선택 및 AwaitChoice | feature | core/battle | P1 | M |
| IMP-079 | [IMP-079] TMP 및 한글 폰트 사전 검증 | analysis | ui | P1 | M |

## MS-02 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-009 | [IMP-009] BattleContext 및 전투 수명 | feature | core/battle | P1 | M |
| IMP-010 | [IMP-010] 전장 슬롯 및 독립 보스 | feature | core/battle | P1 | M |
| IMP-011 | [IMP-011] 라운드 및 턴 진행 | feature | core/battle | P1 | M |
| IMP-012 | [IMP-012] 공격·대상 선택·도발 | feature | core/battle | P1 | M |
| IMP-013 | [IMP-013] 피해·방어·반격 | feature | core/battle | P1 | M |
| IMP-014 | [IMP-014] 사망 그룹 및 제거 | feature | core/battle | P1 | M |
| IMP-015 | [IMP-015] 적 대기열 및 즉시 충원 | feature | core/enemy | P1 | M |
| IMP-016A | [IMP-016A] 적 AI 행동 예고 | feature | core/enemy | P1 | M |
| IMP-016B | [IMP-016B] 적 행동 실행 및 재선택 | feature | core/enemy | P1 | M |
| IMP-017 | [IMP-017] 보스 패턴 및 페이즈 | feature | core/enemy | P2 | M |
| IMP-018 | [IMP-018] 전투 시스템 통합 검증 | test | core/battle | P1 | M |
| IMP-073 | [IMP-073] 전투 포기 및 세션 종료 | feature | core/battle | P1 | M |

## MS-03 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-019 | [IMP-019] 클래스 및 플레이어 상태 | feature | core/battle | P1 | M |
| IMP-020 | [IMP-020] Crystal 자원 관리 | feature | core/card | P1 | S |
| IMP-021 | [IMP-021] 덱·드로우·손패·버림 | feature | core/card | P1 | M |
| IMP-022 | [IMP-022] 공통 카드 사용 및 효과 실행 | feature | core/card | P1 | M |
| IMP-023 | [IMP-023] 몬스터 생성 및 소환 | feature | core/monster | P1 | M |
| IMP-024A | [IMP-024A] NEC 희생 및 사망 효과 | feature | core/monster/card | P1 | M |
| IMP-024B | [IMP-024B] HOL 회복 및 부활 | feature | core/monster/card | P1 | M |
| IMP-025A | [IMP-025A] ELE 융합 | feature | core/monster/card | P1 | M |
| IMP-025B | [IMP-025B] BEA 진화 | feature | core/monster | P1 | M |
| IMP-026A | [IMP-026A] 전투 상태이상 및 Shield | feature | core/status | P1 | M |
| IMP-026B | [IMP-026B] 노드 버프·층 디버프·정화 | feature | core/status/run | P1 | M |
| IMP-026C | [IMP-026C] 고유 능력·오라·효과 출처 | feature | core/status/monster | P1 | M |
| IMP-027 | [IMP-027] 플레이어 시스템 통합 검증 | test | core/battle/card/monster/status | P1 | M |
| IMP-074 | [IMP-074] 카드 키워드 및 임시 카드 수명 | feature | core/card | P1 | M |
| IMP-075 | [IMP-075] 원소 변환 및 카드 형태 유지 | feature | core/card/monster | P1 | M |

## MS-04 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-028 | [IMP-028] 런 상태 및 시작 | feature | core/run | P1 | M |
| IMP-029A | [IMP-029A] 5층 45노드 맵 생성 | feature | core/run | P1 | M |
| IMP-029B | [IMP-029B] 노드 및 층 이동 | feature | core/run | P1 | M |
| IMP-030A | [IMP-030A] 카드·골드·회복·TOP 보상 | feature | core/run | P2 | M |
| IMP-030B | [IMP-030B] 유물 획득 및 보유 관리 | feature | core/run | P2 | M |
| IMP-031 | [IMP-031] 상점·경제·카드 제거 | feature | core/run | P2 | M |
| IMP-032A | [IMP-032A] 이벤트 시스템 | feature | core/run | P2 | M |
| IMP-032B | [IMP-032B] 휴식·버프·정화 | feature | core/run | P2 | M |
| IMP-033A | [IMP-033A] 런 종료·정산·영수증 | feature | core/meta | P2 | M |
| IMP-033B | [IMP-033B] 통계·시간·결과 스냅샷 | feature | core/run | P2 | M |
| IMP-034A | [IMP-034A] 프로필·클래스 해금 | feature | core/meta | P2 | M |
| IMP-034B | [IMP-034B] 업적 관리 | feature | core/meta | P2 | M |
| IMP-035 | [IMP-035] 런·프로필 통합 검증 | test | core/run | P1 | M |
| IMP-076 | [IMP-076] 이벤트 특수 전투 | feature | core/run | P1 | M |
| IMP-077 | [IMP-077] 유물 효과 실행 및 제한 | feature | core/battle | P1 | M |

## MS-05 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-038 | [IMP-038] 클래스 및 시작 덱 | feature | card/data | P2 | M |
| IMP-039A | [IMP-039A] NEC 카드 | feature | card/data | P2 | M |
| IMP-039B | [IMP-039B] ELE 카드 | feature | card/data | P2 | M |
| IMP-039C | [IMP-039C] BEA 카드 | feature | card/data | P2 | M |
| IMP-039D | [IMP-039D] HOL 카드 | feature | card/data | P2 | M |
| IMP-039E | [IMP-039E] 공용 카드 및 저주 | feature | card/data | P2 | M |
| IMP-040A | [IMP-040A] NEC 몬스터 및 토큰 | feature | monster/data | P2 | M |
| IMP-040B | [IMP-040B] ELE 몬스터 및 융합 | feature | monster/data | P2 | M |
| IMP-040C | [IMP-040C] BEA 몬스터 및 진화 | feature | monster/data | P2 | M |
| IMP-040D | [IMP-040D] HOL 몬스터 | feature | monster/data | P2 | M |
| IMP-040E | [IMP-040E] 공용 몬스터 | feature | monster/data | P2 | M |
| IMP-041A | [IMP-041A] 일반·정예 적 | feature | enemy/data | P2 | M |
| IMP-041B | [IMP-041B] 보스 및 패턴 | feature | enemy/data | P2 | M |
| IMP-041C | [IMP-041C] 전투 인카운터 | feature | enemy/data | P2 | M |
| IMP-042 | [IMP-042] 상태이상 및 노드 버프 | feature | status/data | P2 | S |
| IMP-043A | [IMP-043A] 유물 데이터 | feature | data/run | P2 | M |
| IMP-043B | [IMP-043B] 이벤트·보상·런 데이터 | feature | data/run | P2 | M |
| IMP-082 | [IMP-082] Composite Core 실행 기능 구현 — F6~F9 런타임 지원 | feature | core/card/monster/status | P1 | M |
| IMP-084 | [IMP-084] Unity 테스트 어셈블리 컴파일 호환성 복구 | bug | core | P1 | S |
| IMP-085 | [IMP-085] PlayMode 테스트 계약 복구 | bug | ui/battle | P1 | S |
| IMP-086 | [IMP-086] Unity Windows x64 빌드 환경 안정화 | bug | ui/data | P1 | M |
| IMP-087 | [IMP-087] 공식 적·보스·인카운터 전투 런타임 연결 | feature | enemy/battle/core | P1 | L |
| IMP-088 | [IMP-088] 공식 카드 효과 실행 기반 및 단일·기본 복합 효과 | feature | card/battle/core | P1 | L |
| IMP-089 | [IMP-089] 공식 클래스·공용 스킬 복합 효과 런타임 | feature | card/battle/core | P1 | L |
| IMP-090 | [IMP-090] 공식 몬스터 특성 실행 기반 및 전투 트리거 | feature | monster/battle/core | P1 | L |
| IMP-091 | [IMP-091] 진화·부활·회복 연동 몬스터 특성 | feature | monster/battle/core | P1 | L |
| IMP-044 | [IMP-044] 전체 콘텐츠 데이터 통합 | test | data/core | P1 | L |

## MS-06 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-045A | [IMP-045A] 런 저장 스키마 | feature | run/save/data | P1 | M |
| IMP-045B | [IMP-045B] 프로필 저장 스키마 및 버전 | feature | meta/save/data | P1 | M |
| IMP-047 | [IMP-047] 체크포인트 저장 및 이어하기 | feature | run/save | P1 | M |
| IMP-048 | [IMP-048] 프로필 저장 및 정산 복구 | feature | meta/save | P1 | M |
| IMP-049A | [IMP-049A] 복원 및 후보 데이터 통합 검증 | test | run/save/status | P1 | M |
| IMP-049B | [IMP-049B] 저장 실패·원본 보호·정산 검증 | test | save/run/meta | P1 | M |
| IMP-078 | [IMP-078] RNG 상태 직렬화 및 복원 | feature | core/save | P1 | M |

## MS-07 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-050A | [IMP-050A] Core·Unity 바인딩 및 프리팹 | feature | ui | P1 | M |
| IMP-050B | [IMP-050B] 입력 잠금·소유권·복구 | feature | ui | P1 | M |
| IMP-050C | [IMP-050C] TMP·한글 폰트·문자열 적용 | feature | ui | P1 | M |
| IMP-051 | [IMP-051] 타이틀 및 클래스 선택 | feature | ui | P1 | M |
| IMP-052A | [IMP-052A] 전장 배치 및 슬롯 UI | feature | ui | P2 | M |
| IMP-052B | [IMP-052B] 전투 HUD·행동 예고·상태 표시 | feature | ui | P2 | M |
| IMP-053 | [IMP-053] 카드 프레임·손패·대상 선택 | feature | ui | P2 | M |
| IMP-054A | [IMP-054A] NEC·HOL 특수 선택 UI | feature | ui | P2 | M |
| IMP-054B | [IMP-054B] ELE·BEA 특수 선택 UI | feature | ui | P2 | M |
| IMP-055 | [IMP-055] 맵 및 노드 UI | feature | ui | P2 | M |
| IMP-056A | [IMP-056A] 보상 및 상점 UI | feature | ui | P2 | M |
| IMP-056B | [IMP-056B] 이벤트 및 휴식 UI | feature | ui | P2 | M |
| IMP-057A | [IMP-057A] 결과·프로필·해금·업적 UI | feature | ui | P2 | M |
| IMP-057B | [IMP-057B] 저장·복구·정산·오류 UI | feature | ui | P2 | M |
| IMP-059A | [IMP-059A] UI 전환·입력·재생 통합 | feature | ui | P1 | M |
| IMP-080 | [IMP-080] 이벤트 재생·속도·스킵 | feature | ui | P1 | M |
| IMP-092 | [IMP-092] 공식 문구 표 데이터·로더 | feature | data/ui | P1 | L |
| IMP-093 | [IMP-093] 함정 시스템 구현·연결 | feature | battle/card/data/ui | P1 | L |
| IMP-094 | [IMP-094] 공식 경로 통합 스모크 | test | ui/run/save | P1 | M |
| IMP-095 | [IMP-095] 레거시 제거 1단계(MS-07) | refactor | run/battle/ui/save | P1 | L |
| IMP-109 | [IMP-109] E3 공식 밸런스 및 클래스 시작 유물·TOP 제한 통합 구현 | feature | data/battle/card/run/ui/save | P1 | XL |

## MS-08 작업 목록

`REVISION-MS08-DOCS-01` 재편으로 MS-08 기존 15개 작업을 유효 대표 7개(권장 실행 순서: `#250 IMP-060` → `#251 IMP-061A` → `#255 IMP-063` → `#395 IMP-099` → `#254 IMP-062` → `#392 IMP-096` → `#256 IMP-064`)로 재편한다. 아래 유효 작업표는 `work-items.json` 활성 항목과 1:1 일치한다.

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-060 | [IMP-060] 시뮬레이터 기반 및 공통 정책 | feature | sim/core | P2 | M |
| IMP-061A | [IMP-061A] BOT-TEMPO 정책 | feature | sim/core | P2 | M |
| IMP-062 | [IMP-062] 전체 런 실행 정책 | feature | sim/run/core | P2 | M |
| IMP-063 | [IMP-063] 통계·재현성·결과 보고 | feature | sim/core/data | P2 | M |
| IMP-064 | [IMP-064] 공식 밸런스 평가 | test | sim/core/ui/battle/run/save/data | P1 | L |
| IMP-096 | [IMP-096] 맵 구성 성립 검사 도구 | feature | run/data | P1 | S |
| IMP-099 | [IMP-099] Unity 통합 중간 검증(MS-08) | test | ui/core/battle/run/save/data | P1 | M |

### MS-08 흡수 작업 추적표 (8건 — 이력·HOLD 보존, 유효·완료 집계 제외)

| 흡수 ID | 원래 Issue | 대표 ID | 대표 Issue | 승계 책임 및 보존 사항 |
| --- | --- | --- | --- | --- |
| [흡수] IMP-061B | #252 | IMP-061A | #251 | BOT-SURVIVE 독립 정책·휴식 3기능 평가(단일 정책 통합 금지) |
| [흡수] IMP-061C | #253 | IMP-061A | #251 | BOT-SYNERGY 독립 정책·클래스 공식 명령 평가(단일 정책 통합 금지) |
| [흡수] IMP-081 | #257 | IMP-063 | #255 | DL-HBE v1 공식 17산식·5Gate 정적 평가(실제 승률과 분리) |
| [흡수] IMP-059B | #248 | IMP-099 | #395 | 기능 화면 21종 가독성·해상도·설정·RC-UI30·31 공통 대체 계약; 기존 HOLD·RD-20/MS-07 승인 게이트 전부 승계 |
| [흡수] IMP-097 | #393 | IMP-099 | #395 | 중간 Core 및 데이터 통합 QA; #258 계승 HOLD 전부 승계 |
| [흡수] IMP-098 | #394 | IMP-062 | #254 | 단일 경로 45노드 전체 런 통합 QA |
| [흡수] IMP-100 | #396 | IMP-064 | #256 | 집중 기능 시나리오·#383/M10/G02~04 재검증 (함께 승계했던 MS-08 실제 플레이 4런은 `REVISION-MS08-HUMAN-PLAY-01`로 `IMP-068 #261`에 재이관) |
| [흡수] IMP-101 | #397 | IMP-064 | #256 | 중간 Windows Player 빌드·스모크(실제 Player 스모크 선행 실행 순서 명시); 외부 PC·UIA·F035 잔여 책임 보존 |

## MS-09 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-102 | [IMP-102] 랜덤 분기형 맵 구현 | feature | run/ui/save/data | P1 | L |
| IMP-103 | [IMP-103] 분기 맵 자동 검증(MS-09) | test | sim/run/core | P1 | M |
| IMP-104 | [IMP-104] 분기 맵 실플레이 검증(MS-09) | test | ui/battle/run/save | P1 | M |

## MS-10 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-058A1 | [IMP-058A1] 픽셀 아트 제작 규격 | docs | ui | P2 | M |
| IMP-058A2a | [IMP-058A2a] NEC 몬스터·토큰 이미지 | feature | ui | P2 | M |
| IMP-058A2b | [IMP-058A2b] ELE 몬스터·융합 이미지 | feature | ui | P2 | M |
| IMP-058A2c | [IMP-058A2c] BEA 몬스터·진화 이미지 | feature | ui | P2 | M |
| IMP-058A2d | [IMP-058A2d] HOL 몬스터 이미지 | feature | ui | P2 | M |
| IMP-058A2e | [IMP-058A2e] 공용 몬스터 이미지 | feature | ui | P2 | M |
| IMP-058A2f | [IMP-058A2f] 일반·정예 적 이미지 | feature | ui | P2 | M |
| IMP-058A2g | [IMP-058A2g] 보스 5종 이미지 | feature | ui | P2 | M |
| IMP-058A3a | [IMP-058A3a] NEC 카드 이미지 | feature | ui | P2 | M |
| IMP-058A3b | [IMP-058A3b] ELE 카드 이미지 | feature | ui | P2 | M |
| IMP-058A3c | [IMP-058A3c] BEA 카드 이미지 | feature | ui | P2 | M |
| IMP-058A3d | [IMP-058A3d] HOL 카드 이미지 | feature | ui | P2 | M |
| IMP-058A3e | [IMP-058A3e] 공용 카드·저주 이미지 | feature | ui | P2 | M |
| IMP-058A3f | [IMP-058A3f] 유물 이미지 | feature | ui | P2 | M |
| IMP-058A3g | [IMP-058A3g] 카드 프레임·UI 아이콘 | feature | ui | P2 | M |
| IMP-058A4 | [IMP-058A4] 전투 배경 10종 | feature | ui | P2 | M |
| IMP-058A5 | [IMP-058A5] 공용 픽셀 VFX | feature | ui | P2 | M |
| IMP-105 | [IMP-105] 연출 재생·속도·생략 연결 | feature | ui | P1 | M |

## MS-11 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-058B | [IMP-058B] 사운드·배경 음악 | feature | ui | P2 | M |
| IMP-106 | [IMP-106] 음향 사건 연결·동기화 | feature | ui | P1 | M |

## MS-12 작업 목록

| ID | 작업명 | Type | Area | 초기 Priority | 초기 Size |
| --- | --- | --- | --- | --- | --- |
| IMP-065 | [IMP-065] 전체 Core 회귀 검증 | test | core/battle/run/save/data | P1 | M |
| IMP-066 | [IMP-066] 전체 런 자동화 검증 | test | sim/run/core | P1 | M |
| IMP-067 | [IMP-067] Unity EditMode·PlayMode 통합 검증 | test | ui/core/data | P1 | M |
| IMP-068 | [IMP-068] 45노드 실제 플레이 QA | test | ui/battle/run/save | P1 | L |
| IMP-069 | [IMP-069] 최종 결함 및 출시 조건 검증 | test | core/ui/data/save | P1 | M |
| IMP-070 | [IMP-070] Windows 빌드 및 안정 버전 검증 | test | ui/data/core/save | P1 | M |
| IMP-107 | [IMP-107] 레거시 제거 2단계(MS-12) | refactor | data/ui | P1 | M |
| IMP-108 | [IMP-108] 최종 가독성·해상도·외부 PC 검증(MS-12) | test | ui | P1 | M |

## 별도 설계 변경 작업 DESIGN-UI-01

UI-REV01~12의 변경 후보를 별도 설계로 검토한다. 제품 진척률과 Milestone에서 제외한다. UI-REV01은 기능 배치(RD-20 §5, MS-07 IMP-052A)와 시각 표현(MS-10)으로 나눈다. 기능 배치는 RD-20 개정 승인으로 확정되며 DESIGN-UI-01을 기다리지 않는다. 상하 대치형 안은 폐기한다. DESIGN-UI-01은 시각 계약만 맡고 MS-10 앞에 끝낸다. 그림 규격은 640×360 격자 픽셀 아트(REVISION-DESIGN-01 §14.4.1)다. UI-REV04의 고해상도 픽셀 안은 채택하지 않는다.

## 작업 분할·추가·제외 변경 절차

범위와 완료 조건, 후속 의존성, 시험 계약에 미치는 영향을 검토하고 사용자 승인 후 IP와 관련 Issue를 갱신한다.
