# PM-00 — DarkLegion 운영 정책 목차

DarkLegion의 프로젝트 관리, GitHub 운영, 검증 및 AI 협업에 적용하는 PM 운영 정책의 참조점이다. 제품 요구사항과 구현 기준은 [RP 재기획 인덱스](../replan/RP-00_재기획_문서_인덱스.md)와 [RD 세부 설계 계획](../redesign/RD-00_전체_세부_설계_계획.md)에서 확인한다.

## 정책 문서

| 문서 | 정책 범위 | 정책 수 |
| --- | --- | ---: |
| [PM-01 프로젝트 관리 기본 원칙](PM-01-management-principles.md) | P01–P50 | 50 |
| [PM-02 기존 Issue·PR 정리 및 코드 인계](PM-02-legacy-management.md) | P51–P80 | 30 |
| [PM-03 브랜치 운영 정책](PM-03-branch-management.md) | P81–P100 | 20 |
| [PM-04 Issue 작성 및 분류](PM-04-issue-management.md) | P101–P122 | 22 |
| [PM-05 PR 생성·검토·병합](PM-05-pr-management.md) | P123–P146 | 24 |
| [PM-06 Milestone·Projects·진행률](PM-06-project-management.md) | P147–P170 | 24 |
| [PM-07 AI 작업 및 인수인계](PM-07-ai-collaboration.md) | P171–P196 | 26 |
| [PM-08 운영 정책과 적용 검증](PM-08-governance.md) | P197–P214 | 18 |
| 합계 | P01–P214 | 214 |

## 작업별 참조

- 작업 선택, 의존성 및 완료 판정은 [PM-01](PM-01-management-principles.md)을 참조한다.
- 기존 Issue·PR 및 고유 변경을 다룰 때는 [PM-02](PM-02-legacy-management.md)와 [PM-03](PM-03-branch-management.md)을 참조한다.
- Issue 작성과 PR 검증은 [PM-04](PM-04-issue-management.md)와 [PM-05](PM-05-pr-management.md)를 참조한다.
- Milestone, 작업 상태 및 진행률은 [PM-06](PM-06-project-management.md)을 참조한다.
- 사용자·PM·개발 AI의 역할과 인계는 [PM-07](PM-07-ai-collaboration.md)을 참조한다.
- 정책 변경, 승인 기록, 예외 및 적용 검증은 [PM-08](PM-08-governance.md)을 참조한다.

## 문서의 적용과 승인

사용자는 최종 결정과 승인을 담당한다. ChatGPT PM은 설계·계획과 결과 검토를 담당하며, 개발 AI는 승인 범위의 파일 변경, 테스트 및 Git 작업을 수행한다.

정책 항목은 PM-01~PM-08 승인 대화의 번호별 정책 표를 기준으로 수록했다. 적용 기준은 같은 대화의 세부 설명과 GITHUB-SETUP-01~04에서 확인한 운영 설정을 반영한다. 정책이나 공식 요구사항의 충돌은 사용자 승인과 변경 이력을 통해 처리한다.

[Issue 템플릿](../../.github/ISSUE_TEMPLATE/work-item.md)과 [PR 템플릿](../../.github/pull_request_template.md)은 작업 기록에 사용한다. 정책 문서의 승인과 실제 GitHub 운영 설정 검증은 각각 기록한다. 신규 제품 구현 계획은 별도 승인 대상이다.
