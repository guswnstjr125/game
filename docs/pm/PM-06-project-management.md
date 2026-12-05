# PM-06 — Milestone·Projects·진행률

[PM 운영 정책 목차](PM-00-index.md)

## 적용 기준

[DarkLegion Development](https://github.com/users/guswnstjr125/projects/2)에서 Issue의 Status, Priority, Size를 관리한다. 상태는 Backlog, Blocked, Ready, In Progress, Review, Done이다. 착수 가능한 작업은 Ready Queue에서 찾고, 검토 및 승인 대기는 Review Queue, 차단 작업은 Blocked에서 확인한다. Overview는 전체 작업, Board는 상태별 작업, Milestones는 단계별 작업을 확인하는 화면이다.

설계 진행률은 승인된 설계 단계 수를 전체 설계 단계 수로 나눈다. 개발 진행률은 최종 완료된 유효 Issue 수를 전체 유효 개발 Issue 수로 나눈다. Milestone도 해당 단계의 유효 Issue로 계산한다. 대체·취소·중복·폐기 Issue는 활성 보드와 개발 진행률에서 제외하고 원래 소속과 종료 사유를 이력으로 남긴다. 상태와 종료 사유의 관계는 [PM-08](PM-08-governance.md)을 따른다.

현재 Projects에는 추가된 Issue를 Backlog로 지정하는 워크플로가 있다. Issue·PR 자동 등록과 자동 Done·종료는 비활성화되어 있다. Milestone 그룹 설정은 실제 Milestone 생성 이후로 보류하고 기본 Priority P2는 직접 지정한다. 신규 Issue 및 Milestone 등록 시점은 [PM-04](PM-04-issue-management.md)와 P148을 따른다.

## Milestone과 Projects

| 정책 | 내용 |
| --- | --- |
| P147 | GitHub Milestone을 단계별 개발 목표 관리에 사용한다. |
| P148 | Milestone은 승인된 신규 구현 계획을 근거로 구성한다. |
| P149 | GitHub Projects를 작업 상태 관리에 사용한다. |
| P150 | DarkLegion 개발 프로젝트 보드는 하나로 운영한다. |
| P151 | 작업 상태는 Projects의 Status 필드에서 관리한다. |
| P152 | 우선순위와 작업 크기는 Projects 필드로 관리한다. |
| P153 | 동일한 관리 정보를 Label과 Projects에 중복 등록하지 않는다. |
| P154 | Issue를 프로젝트 보드의 기본 관리 단위로 사용한다. |
| P155 | PR을 독립 개발 작업으로 중복 집계하지 않는다. |
| P156 | 작업 상태와 목적에 따른 조회 화면을 구성한다. |
| P157 | Ready 상태를 신규 작업 선정 기준으로 사용한다. |

## 진행률 산정

| 정책 | 내용 |
| --- | --- |
| P158 | 설계 진행률과 개발 진행률을 구분한다. |
| P159 | 유효 Issue 개수를 기준으로 개발 진행률을 산정한다. |
| P160 | 최종 완료 조건을 충족한 Issue만 완료율에 반영한다. |
| P161 | 대체·취소·중복·폐기 Issue를 완료율에서 제외한다. |
| P162 | 작업 크기별 진행률 가중치는 사용하지 않는다. |
| P163 | 전체 작업 범위 변경 시 진행률 분모 변경 사유를 기록한다. |

## 단계 완료와 검증

| 정책 | 내용 |
| --- | --- |
| P164 | Milestone 완료에는 단계별 통합 검증이 필요하다. |
| P165 | Milestone 종료에는 PM 검토 및 사용자 승인이 필요하다. |
| P166 | Milestone 완료와 안정 버전 반영을 구분한다. |
| P167 | 기존 제품 개발률과 신규 제품 개발률을 구분한다. |
| P168 | 기존 #76 방식의 수동 중복 진행률 관리를 폐지한다. |
| P169 | AI별 프로젝트 보드 및 작업 대기열을 생성하지 않는다. |
| P170 | 실제 Milestone 및 Projects 구성은 적용 단계에서 검증한다. |
